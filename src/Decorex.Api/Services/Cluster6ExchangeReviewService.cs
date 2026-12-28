using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class Cluster6ExchangeReviewService
{
    private readonly AppDbContext _db;
    private readonly IPaymentProvider _paymentProvider;

    public Cluster6ExchangeReviewService(AppDbContext db, IPaymentProvider paymentProvider)
    {
        _db = db;
        _paymentProvider = paymentProvider;
    }

    // --- 1. Pre-Handoff Address Amendment with Customer Consent & Undispatched Shipment Allocation (C16 / P0 #3) ---
    public async Task<AddressAmendmentDto> CreateAddressAmendmentAsync(Guid orderId, string customerId, CreateAddressAmendmentRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(orderId, ct);
        var order = await _db.Orders.Include(o => o.Shipments).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot amend address on another customer's order.");
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Completed or OrderStatus.Delivered)
            throw new DomainException("INVALID_ORDER_STATE", $"Cannot amend address when order status is {order.Status}.");

        List<Shipment> affectedShipments;
        if (req.TargetShipmentId.HasValue)
        {
            var target = order.Shipments.FirstOrDefault(s => s.Id == req.TargetShipmentId.Value)
                ?? throw new KeyNotFoundException("Target shipment not found on this order.");
            if (!CanAmendUndispatchedShipment(target))
                throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Target shipment has already been handed off to carrier.", StatusCodes.Status409Conflict);
            affectedShipments = new List<Shipment> { target };
        }
        else
        {
            affectedShipments = order.Shipments.Where(s => CanAmendUndispatchedShipment(s)).ToList();
            if (affectedShipments.Count == 0)
                throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Delivery address can only be amended before carrier handoff.", StatusCodes.Status409Conflict);
        }

        var validWard = await _db.LocalityWards.AnyAsync(w => w.Code == req.NewWardCode && w.ProvinceCode == req.NewProvinceCode && w.IsActive, ct);
        if (!validWard)
            throw new DomainException("INVALID_LOCALITY", "Selected ward does not belong to the selected province.");

        var prevCount = await _db.AddressAmendmentRequests.CountAsync(a => a.OrderId == order.Id, ct);
        var prevSnapshot = JsonSerializer.Serialize(new
        {
            order.RecipientName,
            order.RecipientPhone,
            order.ProvinceCode,
            order.ProvinceNameSnapshot,
            order.WardCode,
            order.WardNameSnapshot,
            order.StreetLineSnapshot
        });

        var entity = new AddressAmendmentRequest
        {
            OrderId = order.Id,
            TargetShipmentId = req.TargetShipmentId,
            VersionNumber = prevCount + 1,
            RequestedByCustomerId = customerId,
            AffectedShipmentIdsJson = JsonSerializer.Serialize(affectedShipments.Select(s => s.Id).ToList()),
            PreviousAddressSnapshotJson = prevSnapshot,
            NewRecipientName = req.NewRecipientName.Trim(),
            NewRecipientPhone = req.NewRecipientPhone.Trim(),
            NewProvinceCode = req.NewProvinceCode.Trim(),
            NewWardCode = req.NewWardCode.Trim(),
            NewStreetLine = req.NewStreetLine.Trim(),
            Status = "PendingSellerReview"
        };
        _db.AddressAmendmentRequests.Add(entity);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N23", $"{entity.Id}:requested", "AddressAmendment", entity.Id.ToString(),
            $"/seller/orders/{order.Id}?amendment={entity.Id}", "Yêu cầu thay đổi địa chỉ giao hàng", "Delivery address amendment requested", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToAddressAmendmentDto(entity);
    }

    public async Task<AddressAmendmentDto> ReviewAddressAmendmentAsync(Guid orderId, Guid amendmentId, string sellerId, ReviewAddressAmendmentRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(orderId, ct);
        var entity = await _db.AddressAmendmentRequests.FirstOrDefaultAsync(a => a.Id == amendmentId && a.OrderId == orderId, ct)
            ?? throw new KeyNotFoundException("Address amendment request not found.");
        if (entity.Status != "PendingSellerReview")
            throw new DomainException("AMENDMENT_ALREADY_REVIEWED", "This address amendment has already been reviewed.");

        var order = await _db.Orders.Include(o => o.Shipments).Include(o => o.Obligations).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");

        var affectedIds = JsonSerializer.Deserialize<List<Guid>>(entity.AffectedShipmentIdsJson) ?? new List<Guid>();
        var affectedShipments = order.Shipments.Where(s => affectedIds.Contains(s.Id)).ToList();
        if (req.Approve && (affectedShipments.Count == 0 || affectedShipments.Any(s => !CanAmendUndispatchedShipment(s))))
            throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Cannot approve address change after affected shipment handoff.", StatusCodes.Status409Conflict);

        entity.SellerNotes = req.SellerNotes?.Trim();
        entity.ReviewedAtUtc = DateTimeOffset.UtcNow;

        if (!req.Approve)
        {
            entity.Status = "Rejected";
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N23", $"{entity.Id}:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/account/orders/{order.Id}?amendment={entity.Id}", "Yêu cầu đổi địa chỉ được cập nhật", "Address amendment updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ToAddressAmendmentDto(entity);
        }

        entity.ShippingFeeDeltaVnd = req.ShippingFeeDeltaVnd;

        // P0 #3: If Seller proposes an INCREASED shipping fee, DO NOT overwrite Order address or create charge/QR before Customer consent!
        if (req.ShippingFeeDeltaVnd > 0)
        {
            entity.Status = "AwaitingCustomerApproval";
            entity.CustomerResponseDeadlineUtc = DateTimeOffset.UtcNow.AddHours(48);
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N23", $"{entity.Id}:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/account/orders/{order.Id}?amendment={entity.Id}", "Yêu cầu đổi địa chỉ được cập nhật", "Address amendment updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ToAddressAmendmentDto(entity);
        }

        // Zero delta or shipping fee DECREASE: apply immediately to affected undispatched shipments and credit/refund any decrease
        await ApplyAddressAmendmentAndCreditDecreaseAsync(order, entity, affectedShipments, ct);
        entity.Status = "Approved";
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N23", $"{entity.Id}:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/account/orders/{order.Id}?amendment={entity.Id}", "Yêu cầu đổi địa chỉ được cập nhật", "Address amendment updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToAddressAmendmentDto(entity);
    }

    public async Task<AddressAmendmentDto> RespondAddressAmendmentAsync(Guid orderId, Guid amendmentId, string customerId, RespondAddressAmendmentRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(orderId, ct);
        var entity = await _db.AddressAmendmentRequests.FirstOrDefaultAsync(a => a.Id == amendmentId && a.OrderId == orderId, ct)
            ?? throw new KeyNotFoundException("Address amendment request not found.");
        var order = await _db.Orders.Include(o => o.Shipments).Include(o => o.Obligations).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot respond to another customer's address amendment.");
        if (entity.Status != "AwaitingCustomerApproval")
            throw new DomainException("INVALID_AMENDMENT_STATE", "This address amendment is not awaiting customer approval.", StatusCodes.Status409Conflict);

        var now = DateTimeOffset.UtcNow;
        if (entity.CustomerResponseDeadlineUtc.HasValue && now > entity.CustomerResponseDeadlineUtc.Value)
        {
            entity.Status = "Expired";
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N23", $"{entity.Id}:customer:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/seller/orders/{order.Id}?amendment={entity.Id}", "Cập nhật phản hồi đổi địa chỉ", "Address amendment response updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new DomainException("AMENDMENT_EXPIRED", "Address amendment proposal has expired; original address remains unchanged.", StatusCodes.Status409Conflict);
        }

        entity.CustomerAccepted = req.Accept;
        entity.CustomerRespondedAtUtc = now;

        if (!req.Accept)
        {
            entity.Status = "DeclinedByCustomer";
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N23", $"{entity.Id}:customer:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/seller/orders/{order.Id}?amendment={entity.Id}", "Cập nhật phản hồi đổi địa chỉ", "Address amendment response updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ToAddressAmendmentDto(entity);
        }

        // Dispatch race guard: verify all affected shipments are STILL PendingDispatch before applying & charging
        var affectedIds = JsonSerializer.Deserialize<List<Guid>>(entity.AffectedShipmentIdsJson) ?? new List<Guid>();
        var affectedShipments = order.Shipments.Where(s => affectedIds.Contains(s.Id)).ToList();
        if (affectedShipments.Count == 0 || affectedShipments.Any(s => !CanAmendUndispatchedShipment(s)))
        {
            entity.Status = "Expired";
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N23", $"{entity.Id}:customer:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/seller/orders/{order.Id}?amendment={entity.Id}", "Cập nhật phản hồi đổi địa chỉ", "Address amendment response updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Affected shipment was dispatched before consent; address and fee remain unchanged.", StatusCodes.Status409Conflict);
        }

        await ApplyAddressAmendmentAndCreditDecreaseAsync(order, entity, affectedShipments, ct);

        if (entity.ShippingFeeDeltaVnd > 0)
        {
            var payRef = $"ADDR{order.OrderNumber.Replace("-", "")}V{entity.VersionNumber}";
            var qr = await _paymentProvider.CreateQrIntentAsync(payRef, entity.ShippingFeeDeltaVnd, ct);
            order.AgreedShippingFeeVnd += entity.ShippingFeeDeltaVnd;
            order.TotalAmountVnd += entity.ShippingFeeDeltaVnd;
            var ob = new PaymentObligation
            {
                OrderId = order.Id,
                Type = ObligationType.ShippingAdjustment,
                Status = ObligationStatus.Pending,
                RevisionNumber = order.Obligations.Count + 1,
                AmountVnd = entity.ShippingFeeDeltaVnd,
                PaymentReference = payRef,
                QrCodePayload = qr.QrCodePayload,
                ExpiresAtUtc = now.AddDays(2)
            };
            _db.PaymentObligations.Add(ob);
            entity.DeltaObligationId = ob.Id;
        }

        entity.Status = "Approved";
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N23", $"{entity.Id}:customer:{entity.Status}", "AddressAmendment", entity.Id.ToString(),
                $"/seller/orders/{order.Id}?amendment={entity.Id}", "Cập nhật phản hồi đổi địa chỉ", "Address amendment response updated", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToAddressAmendmentDto(entity);
    }

    private static bool CanAmendUndispatchedShipment(Shipment shipment) =>
        shipment.Status == ShipmentStatus.PendingDispatch && shipment.DispatchIntentState == DispatchIntentState.None;

    private async Task ApplyAddressAmendmentAndCreditDecreaseAsync(Order order, AddressAmendmentRequest entity, List<Shipment> affectedShipments, CancellationToken ct)
    {
        var province = await _db.LocalityProvinces.FindAsync(new object[] { entity.NewProvinceCode }, ct);
        var ward = await _db.LocalityWards.FindAsync(new object[] { entity.NewWardCode }, ct);

        foreach (var s in affectedShipments)
        {
            s.OverrideRecipientName = entity.NewRecipientName;
            s.OverrideRecipientPhone = entity.NewRecipientPhone;
            s.OverrideProvinceCode = entity.NewProvinceCode;
            s.OverrideWardCode = entity.NewWardCode;
            s.OverrideStreetLine = entity.NewStreetLine;
        }

        // Only overwrite Order-level address if ALL shipments on the order are affected (preserves historical snapshot for already-dispatched wave!)
        if (affectedShipments.Count == order.Shipments.Count)
        {
            order.RecipientName = entity.NewRecipientName;
            order.RecipientPhone = entity.NewRecipientPhone;
            order.ProvinceCode = entity.NewProvinceCode;
            order.ProvinceNameSnapshot = province?.NameVi ?? entity.NewProvinceCode;
            order.WardCode = entity.NewWardCode;
            order.WardNameSnapshot = ward?.NameVi ?? entity.NewWardCode;
            order.StreetLineSnapshot = entity.NewStreetLine;
        }

        if (entity.ShippingFeeDeltaVnd < 0)
        {
            var creditVnd = Math.Min(Math.Abs(entity.ShippingFeeDeltaVnd), order.AgreedShippingFeeVnd);
            order.AgreedShippingFeeVnd = Math.Max(0, order.AgreedShippingFeeVnd - creditVnd);
            order.TotalAmountVnd = Math.Max(0, order.TotalAmountVnd - creditVnd);

            long remainingCredit = creditVnd;
            foreach (var ob in order.Obligations
                .Where(o => o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid)
                .OrderByDescending(o => o.CreatedAtUtc))
            {
                if (remainingCredit <= 0) break;
                var unpaid = Math.Max(0, ob.AmountVnd - ob.PaidAmountVnd);
                var reduce = Math.Min(unpaid, remainingCredit);
                if (reduce > 0)
                {
                    ob.AmountVnd -= reduce;
                    if (ob.PaidAmountVnd >= ob.AmountVnd) ob.Status = ObligationStatus.Paid;
                    remainingCredit -= reduce;
                }
            }

            if (remainingCredit > 0 && order.PaidAmountVnd > order.RefundedAmountVnd)
            {
                var refundAmt = Math.Min(remainingCredit, order.PaidAmountVnd - order.RefundedAmountVnd);
                var refund = new RefundRecord
                {
                    OrderId = order.Id,
                    IdempotencyKey = $"addr-decrease:{entity.Id:N}",
                    AmountVnd = refundAmt,
                    Status = RefundStatus.PendingApproval,
                    ExecutionMode = "Manual"
                };
                _db.RefundRecords.Add(refund);
                entity.DecreaseRefundId = refund.Id;
            }
        }

        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    // --- 1a. Durable Read: Address Amendments (Owning Customer or Seller; Owner/Other Customer denied) ---
    public async Task<IReadOnlyList<AddressAmendmentDto>> ListAddressAmendmentsAsync(Guid orderId, string userId, string role, CancellationToken ct)
    {
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        EnsureCustomerOwnerOrSeller(order.CustomerId, userId, role, "address amendments");

        var list = await _db.AddressAmendmentRequests
            .AsNoTracking()
            .Where(a => a.OrderId == orderId)
            .OrderBy(a => a.VersionNumber)
            .ThenBy(a => a.CreatedAtUtc)
            .ToListAsync(ct);
        return list.Select(ToAddressAmendmentDto).ToList();
    }

    // --- 1b. Manual Alternate Carrier Explicit Quote + Customer Consent (P0 #3) ---
    public async Task<ManualCarrierQuoteDto> GetManualCarrierQuoteAsync(Guid shipmentId, string userId, string role, CancellationToken ct)
    {
        var shipment = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == shipment.OrderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        EnsureCustomerOwnerOrSeller(order.CustomerId, userId, role, "manual carrier quote");

        if (!shipment.ManualQuoteProposedAtUtc.HasValue || !shipment.ManualQuoteFeeVnd.HasValue)
        {
            throw new KeyNotFoundException("No manual carrier quote exists for this shipment.");
        }

        return new ManualCarrierQuoteDto(
            shipment.Id, shipment.OrderId, shipment.ManualQuoteCarrierName, shipment.ManualQuoteFeeVnd,
            shipment.AgreedCustomerFeeVnd, shipment.ManualQuoteFeeVnd.Value - shipment.AgreedCustomerFeeVnd,
            shipment.ManualQuoteCustomerApproved, shipment.ManualQuoteNotes,
            shipment.ManualQuoteProposedAtUtc, shipment.ManualQuoteApprovedAtUtc);
    }

    public async Task<ExchangeCaseDto> GetExchangeCaseAsync(Guid caseId, string userId, string role, CancellationToken ct)
    {
        var c = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == c.OrderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        EnsureCustomerOwnerOrSeller(order.CustomerId, userId, role, "exchange case");

        return ToExchangeDto(c);
    }

    private static void EnsureCustomerOwnerOrSeller(string orderCustomerId, string userId, string role, string resourceLabel)
    {
        if (role == AppRoles.Seller) return;
        if (role == AppRoles.Customer && string.Equals(orderCustomerId, userId, StringComparison.Ordinal)) return;
        throw new DomainException("FORBIDDEN_PRIVATE_COMMERCE",
            $"Access denied to {resourceLabel}. Only the owning Customer or Seller may access private commerce records.",
            StatusCodes.Status403Forbidden);
    }
    public async Task<ManualCarrierQuoteDto> ProposeManualCarrierQuoteAsync(Guid shipmentId, string sellerId, ProposeManualCarrierQuoteRequest req, CancellationToken ct)
    {
        var settings = await _db.StoreSettings.FirstAsync(ct);
        if (!settings.ManualAlternateCarrierEnabled)
        {
            throw new PrerequisiteMissingException(
                "Manual alternate carrier is disabled in store settings (O04).",
                new[] { "ManualAlternateCarrierEnabled" },
                "/seller/settings");
        }
        if (req.QuotedFeeVnd <= 0)
            throw new DomainException("INVALID_SHIPPING_FEE", "Manual carrier quote fee must be greater than 0 VND (no fake zero fee).");

        var reference = await _db.Shipments.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        if (!CanAmendUndispatchedShipment(shipment))
            throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Cannot propose manual carrier quote after dispatch.", StatusCodes.Status409Conflict);

        shipment.ManualQuoteCarrierName = req.CarrierName.Trim();
        shipment.ManualQuoteFeeVnd = req.QuotedFeeVnd;
        shipment.ManualQuoteNotes = req.Notes?.Trim();
        var quoteTime = DateTimeOffset.UtcNow;
        shipment.ManualQuoteProposedAtUtc = new DateTimeOffset(quoteTime.UtcTicks - quoteTime.UtcTicks % 10, TimeSpan.Zero);
        shipment.ManualQuoteCustomerApproved = false;
        shipment.ManualQuoteApprovedAtUtc = null;
        var customerId = await _db.Orders.Where(o => o.Id == shipment.OrderId).Select(o => o.CustomerId).SingleAsync(ct);
        await CommerceNotifications.ToAccountAsync(_db, customerId, AppRoles.Customer, "N22", $"{shipment.Id}:{shipment.ManualQuoteProposedAtUtc:O}",
            "ManualCarrierQuote", shipment.Id.ToString(), $"/account/orders/{shipment.OrderId}?shipment={shipment.Id}",
            "Đề xuất vận chuyển mới", "New carrier quote proposed", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ManualCarrierQuoteDto(
            shipment.Id, shipment.OrderId, shipment.ManualQuoteCarrierName, shipment.ManualQuoteFeeVnd,
            shipment.AgreedCustomerFeeVnd, req.QuotedFeeVnd - shipment.AgreedCustomerFeeVnd,
            shipment.ManualQuoteCustomerApproved, shipment.ManualQuoteNotes,
            shipment.ManualQuoteProposedAtUtc, shipment.ManualQuoteApprovedAtUtc);
    }

    public async Task<ManualCarrierQuoteDto> RespondManualCarrierQuoteAsync(Guid shipmentId, string customerId, RespondManualCarrierQuoteRequest req, CancellationToken ct)
    {
        var reference = await _db.Shipments.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await _db.Orders.Include(o => o.Obligations).FirstOrDefaultAsync(o => o.Id == shipment.OrderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot respond to another customer's manual carrier quote.");
        if (!shipment.ManualQuoteFeeVnd.HasValue || !shipment.ManualQuoteProposedAtUtc.HasValue)
            throw new DomainException("NO_MANUAL_QUOTE", "No manual carrier quote has been proposed for this shipment.");
        if (shipment.ManualQuoteCustomerApproved)
            throw new DomainException("MANUAL_QUOTE_ALREADY_APPROVED", "This manual carrier quote has already been approved.", StatusCodes.Status409Conflict);
        if (!CanAmendUndispatchedShipment(shipment))
            throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Shipment has already been dispatched.", StatusCodes.Status409Conflict);

        if (!req.ExpectedProposedAtUtc.HasValue || req.ExpectedProposedAtUtc.Value.UtcTicks / 10 != shipment.ManualQuoteProposedAtUtc.Value.UtcTicks / 10)
            throw new DomainException("STALE_MANUAL_QUOTE", "The shipping quote has changed. Load the current quote before responding.", StatusCodes.Status409Conflict);
        var quoteVersion = shipment.ManualQuoteProposedAtUtc.Value;
        var prevFee = shipment.AgreedCustomerFeeVnd;
        var quotedFee = shipment.ManualQuoteFeeVnd.Value;
        var delta = quotedFee - prevFee;

        if (!req.Accept)
        {
            shipment.ManualQuoteCustomerApproved = false;
            shipment.ManualQuoteProposedAtUtc = null;
            shipment.ManualQuoteFeeVnd = null;
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N22", $"{shipment.Id}:{quoteVersion:O}:decision", "ManualCarrierQuote", shipment.Id.ToString(),
                $"/seller/orders/{order.Id}?shipment={shipment.Id}", "Khách hàng phản hồi báo giá vận chuyển", "Customer responded to carrier quote", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new ManualCarrierQuoteDto(shipment.Id, shipment.OrderId, shipment.ManualQuoteCarrierName, null, prevFee, 0, false, shipment.ManualQuoteNotes, null, null);
        }

        // The customer explicitly accepted the final actual alternate-carrier charge for the custom parcel.
        if (!shipment.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase))
        {
            var estimate = order.Obligations.SingleOrDefault(o => o.Type == ObligationType.PendingEstimateShipping && o.Status == ObligationStatus.AwaitingCustomerApproval);
            if (estimate is not null) estimate.Status = ObligationStatus.Cancelled;
        }
        shipment.ManualQuoteCustomerApproved = true;
        shipment.ManualQuoteApprovedAtUtc = DateTimeOffset.UtcNow;
        shipment.AgreedCustomerFeeVnd = quotedFee;
        shipment.CarrierMode = CarrierMode.ManualAlternate;
        shipment.CarrierName = shipment.ManualQuoteCarrierName ?? "ManualCarrier";

        if (delta > 0)
        {
            var payRef = $"MAN{order.OrderNumber.Replace("-", "")}R{order.Obligations.Count + 1}";
            var qr = await _paymentProvider.CreateQrIntentAsync(payRef, delta, ct);
            order.AgreedShippingFeeVnd += delta;
            order.TotalAmountVnd += delta;
            _db.PaymentObligations.Add(new PaymentObligation
            {
                OrderId = order.Id,
                Type = ObligationType.ShippingAdjustment,
                Status = ObligationStatus.Pending,
                RevisionNumber = order.Obligations.Count + 1,
                AmountVnd = delta,
                PaymentReference = payRef,
                QrCodePayload = qr.QrCodePayload,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(2)
            });
        }
        else if (delta < 0)
        {
            var absDelta = Math.Abs(delta);
            order.AgreedShippingFeeVnd = Math.Max(0, order.AgreedShippingFeeVnd - absDelta);
            order.TotalAmountVnd = Math.Max(0, order.TotalAmountVnd - absDelta);
            long rem = absDelta;
            foreach (var ob in order.Obligations.Where(o => o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid).OrderByDescending(o => o.CreatedAtUtc))
            {
                if (rem <= 0) break;
                var unpaid = Math.Max(0, ob.AmountVnd - ob.PaidAmountVnd);
                var red = Math.Min(unpaid, rem);
                if (red > 0)
                {
                    ob.AmountVnd -= red;
                    if (ob.PaidAmountVnd >= ob.AmountVnd) ob.Status = ObligationStatus.Paid;
                    rem -= red;
                }
            }
            if (rem > 0 && order.PaidAmountVnd > order.RefundedAmountVnd)
            {
                _db.RefundRecords.Add(new RefundRecord
                {
                    OrderId = order.Id,
                    IdempotencyKey = $"manual-quote-dec:{shipment.Id:N}",
                    AmountVnd = Math.Min(rem, order.PaidAmountVnd - order.RefundedAmountVnd),
                    Status = RefundStatus.PendingApproval,
                    ExecutionMode = "Manual"
                });
            }
        }

        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N22", $"{shipment.Id}:{quoteVersion:O}:decision", "ManualCarrierQuote", shipment.Id.ToString(),
                $"/seller/orders/{order.Id}?shipment={shipment.Id}", "Khách hàng phản hồi báo giá vận chuyển", "Customer responded to carrier quote", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ManualCarrierQuoteDto(
            shipment.Id, shipment.OrderId, shipment.ManualQuoteCarrierName, quotedFee, prevFee, delta,
            true, shipment.ManualQuoteNotes, shipment.ManualQuoteProposedAtUtc, shipment.ManualQuoteApprovedAtUtc);
    }

    // --- 2. Line+Qty Exchange Cases with Atomic Replacement Reservation & Real Inventory Ledger (C09 / C34 / C36-C37 / Wave 1C) ---
    public async Task<ExchangeCaseDto> OpenExchangeCaseAsync(string customerId, OpenExchangeCaseRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(req.OrderId, ct);

        var order = await _db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == req.OrderId && o.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.Status is not (OrderStatus.Delivered or OrderStatus.Completed))
            throw new DomainException("EXCHANGE_NOT_ELIGIBLE", "Exchanges can only be opened after delivery.");

        var item = order.Items.FirstOrDefault(i => i.Id == req.OrderItemId)
            ?? throw new KeyNotFoundException("Order item not found.");
        if (req.AffectedQty <= 0 || req.AffectedQty > item.Quantity)
            throw new DomainException("INVALID_QTY", $"Affected quantity ({req.AffectedQty}) must be between 1 and purchased quantity ({item.Quantity}).");

        // Cumulative qty cap across ALL non-rejected cases on this OrderItemId (Exchange + Return)
        var alreadyClaimedQty = await _db.AfterSalesCases
            .Where(x => x.OrderId == order.Id && x.OrderItemId == item.Id && (x.Status != AfterSalesStatus.Rejected || x.StockRestored || x.ReplacementDispatchedAtUtc.HasValue))
            .SumAsync(x => x.AffectedQty, ct);
        if (alreadyClaimedQty + req.AffectedQty > item.Quantity)
        {
            throw new DomainException("EXCEEDS_REMAINING_ITEM_QTY",
                $"Requested quantity ({req.AffectedQty}) exceeds remaining eligible quantity ({Math.Max(0, item.Quantity - alreadyClaimedQty)}) on this order line.",
                StatusCodes.Status409Conflict);
        }

        // Credit old item at exact allocated net price paid!
        var oldCreditVnd = (item.NetLineTotalVnd * req.AffectedQty) / item.Quantity;

        var c = new AfterSalesCase
        {
            OrderId = order.Id,
            OrderItemId = item.Id,
            AffectedQty = req.AffectedQty,
            OpenedByUserId = customerId,
            Type = AfterSalesType.Exchange,
            Status = AfterSalesStatus.Open,
            FeeResponsibility = req.FeeResponsibility,
            Reason = req.Reason.Trim(),
            OldItemCreditVnd = oldCreditVnd
        };
        _db.AfterSalesCases.Add(c);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N28", c.Id.ToString(), "AfterSalesCase", c.Id.ToString(),
            $"/seller/after-sales/{c.Id}", "Yêu cầu đổi sản phẩm mới", "New exchange request", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToExchangeDto(c);
    }

    public async Task<ExchangeCaseDto> ProposeExchangeQuoteAsync(Guid caseId, string sellerId, ProposeExchangeQuoteRequest req, CancellationToken ct)
    {
        var reference = await _db.AfterSalesCases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == caseId, ct) ?? throw new KeyNotFoundException("Exchange case not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");
        if (c.Status is not (AfterSalesStatus.Open or AfterSalesStatus.UnderReview) || c.CustomerAcceptedExchangeQuote.HasValue)
            throw new DomainException("INVALID_EXCHANGE_STATE", "Cannot propose or overwrite an exchange quote after customer decision.", StatusCodes.Status409Conflict);

        var variant = await _db.ProductVariants.FirstOrDefaultAsync(v => v.Id == req.ReplacementVariantId && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Replacement variant not found.");
        if (variant.AvailableQty < c.AffectedQty)
            throw new DomainException("INSUFFICIENT_REPLACEMENT_STOCK", $"Replacement SKU {variant.Sku} only has {variant.AvailableQty} available (need {c.AffectedQty}).", StatusCodes.Status409Conflict);

        var replacementTotal = Math.Max(0, (variant.PriceVnd * c.AffectedQty) - req.SellerDiscountVnd);
        c.ReplacementVariantId = variant.Id;
        c.ReplacementUnitPriceVnd = variant.PriceVnd; // Snapshot at proposal time!
        c.SellerDiscountVnd = req.SellerDiscountVnd;
        c.FeeResponsibility = req.FeeResponsibility;
        c.PriceDeltaVnd = replacementTotal - c.OldItemCreditVnd;
        c.Status = AfterSalesStatus.UnderReview;
        c.ResolutionNotes = req.Notes?.Trim();
        c.UpdatedAtUtc = DateTimeOffset.UtcNow;
        c.ExchangeQuoteVersion++;
        var history = JsonSerializer.Deserialize<List<ExchangeQuoteHistoryItem>>(c.ExchangeQuoteHistoryJson ?? "[]") ?? new();
        history.Add(new(c.ExchangeQuoteVersion, variant.Id, variant.PriceVnd, req.SellerDiscountVnd, c.PriceDeltaVnd, c.FeeResponsibility, c.UpdatedAtUtc));
        c.ExchangeQuoteHistoryJson = JsonSerializer.Serialize(history);
        var customerId = await _db.Orders.Where(o => o.Id == c.OrderId).Select(o => o.CustomerId).SingleAsync(ct);
        await CommerceNotifications.ToAccountAsync(_db, customerId, AppRoles.Customer, "N29", $"{c.Id}:quote:{c.ExchangeQuoteVersion}", "AfterSalesCase", c.Id.ToString(),
            $"/account/after-sales/{c.Id}", "Đề xuất đổi sản phẩm đã sẵn sàng", "Exchange quote ready", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToExchangeDto(c);
    }

    public async Task<ExchangeCaseDto> RespondExchangeQuoteAsync(Guid caseId, string customerId, RespondExchangeQuoteRequest req, CancellationToken ct)
    {
        var caseRef = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(caseRef.OrderId, ct);

        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");
        var order = await _db.Orders.Include(o => o.Obligations).FirstOrDefaultAsync(o => o.Id == c.OrderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot respond to another customer's exchange case.");
        if (!c.ReplacementVariantId.HasValue)
            throw new DomainException("EXCHANGE_NOT_PROPOSED", "Seller has not proposed a replacement quote yet.");
        if (c.Status != AfterSalesStatus.UnderReview || c.CustomerAcceptedExchangeQuote.HasValue)
            throw new DomainException("INVALID_EXCHANGE_STATE", "This exchange quote is not awaiting customer response.", StatusCodes.Status409Conflict);

        if (req.ExpectedQuoteVersion != c.ExchangeQuoteVersion)
            throw new DomainException("STALE_EXCHANGE_QUOTE", "Review the current exchange quote before responding.", StatusCodes.Status409Conflict);
        var quoteHistory = JsonSerializer.Deserialize<List<ExchangeQuoteHistoryItem>>(c.ExchangeQuoteHistoryJson ?? "[]") ?? new();
        var quoteIndex = quoteHistory.FindIndex(x => x.Version == c.ExchangeQuoteVersion);
        if (quoteIndex < 0) throw new DomainException("EXCHANGE_QUOTE_UNAVAILABLE", "A versioned exchange quote is required.", StatusCodes.Status409Conflict);
        quoteHistory[quoteIndex] = quoteHistory[quoteIndex] with { Accepted = req.Accept };
        c.ExchangeQuoteHistoryJson = JsonSerializer.Serialize(quoteHistory);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N29", $"{c.Id}:decision:{c.ExchangeQuoteVersion}", "AfterSalesCase", c.Id.ToString(),
            $"/seller/after-sales/{c.Id}", "Khách hàng phản hồi đề xuất đổi sản phẩm", "Customer responded to exchange quote", CommerceNotifications.EmailMode.None, ct);
        var now = DateTimeOffset.UtcNow;
        c.CustomerAcceptedExchangeQuote = req.Accept;
        c.UpdatedAtUtc = now;

        if (!req.Accept)
        {
            c.Status = AfterSalesStatus.Rejected;
            await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ToExchangeDto(c);
        }

        // Atomically reserve replacement stock at customer acceptance!
        var replacementVariant = await _db.ProductVariants.FirstOrDefaultAsync(v => v.Id == c.ReplacementVariantId.Value && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Replacement variant not found.");
        if (replacementVariant.AvailableQty < c.AffectedQty)
        {
            throw new DomainException("INSUFFICIENT_REPLACEMENT_STOCK",
                $"Replacement SKU {replacementVariant.Sku} no longer has {c.AffectedQty} units available.",
                StatusCodes.Status409Conflict);
        }

        replacementVariant.ReservedQty += c.AffectedQty;
        var replacementHold = new StockReservation
        {
            OrderId = order.Id,
            VariantId = replacementVariant.Id,
            Quantity = c.AffectedQty,
            IsBackorderAllocation = false,
            IsCommitted = false,
            IsDispatched = false,
            IsReleased = false,
            ExpiresAtUtc = now.AddDays(14)
        };
        _db.StockReservations.Add(replacementHold);
        c.ReplacementStockReservationId = replacementHold.Id;
        _db.InventoryMovements.Add(new InventoryMovement
        {
            VariantId = replacementVariant.Id,
            MovementType = InventoryMovementType.Reserve,
            QuantityDelta = -c.AffectedQty,
            OnHandAfter = replacementVariant.OnHandQty,
            ReservedAfter = replacementVariant.ReservedQty,
            BackorderUsedAfter = replacementVariant.BackorderUsedQty,
            ReferenceType = "ExchangeCase",
            ReferenceId = c.Id.ToString(),
            Reason = $"Replacement stock reserved on exchange quote acceptance for order {order.OrderNumber}",
            ActorUserId = customerId
        });

        c.Status = AfterSalesStatus.InspectionPending;

        if (c.PriceDeltaVnd > 0)
        {
            var payRef = $"EXCH{order.OrderNumber.Replace("-", "")}{c.Id.ToString("N")[..4].ToUpperInvariant()}";
            var qr = await _paymentProvider.CreateQrIntentAsync(payRef, c.PriceDeltaVnd, ct);
            var ob = new PaymentObligation
            {
                OrderId = order.Id,
                Type = ObligationType.FixedBalance,
                Status = ObligationStatus.Pending,
                RevisionNumber = order.Obligations.Count + 1,
                AmountVnd = c.PriceDeltaVnd,
                PaymentReference = payRef,
                QrCodePayload = qr.QrCodePayload,
                ExpiresAtUtc = now.AddDays(3)
            };
            _db.PaymentObligations.Add(ob);
            order.TotalAmountVnd += c.PriceDeltaVnd;
            c.DeltaObligationId = ob.Id;
        }
        else if (c.PriceDeltaVnd < 0)
        {
            _db.RefundRecords.Add(new RefundRecord
            {
                OrderId = order.Id,
                AfterSalesCaseId = c.Id,
                IdempotencyKey = $"exchange-refund:{c.Id:N}",
                AmountVnd = Math.Abs(c.PriceDeltaVnd),
                Status = RefundStatus.PendingApproval,
                ExecutionMode = "Manual"
            });
        }

        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToExchangeDto(c);
    }

    public async Task<ExchangeCaseDto> ReceiveExchangeReturnAsync(Guid caseId, string sellerId, ReceiveExchangeReturnRequest req, CancellationToken ct)
    {
        var caseRef = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(caseRef.OrderId, ct);

        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");
        if (c.CustomerAcceptedExchangeQuote != true || c.Status != AfterSalesStatus.InspectionPending || c.ReturnReceivedAtUtc.HasValue)
        {
            throw new DomainException("INVALID_EXCHANGE_STATE",
                "Exchange return can only be received once while in InspectionPending status after customer quote acceptance.",
                StatusCodes.Status409Conflict);
        }

        var now = DateTimeOffset.UtcNow;
        c.ReturnReceivedAtUtc = now;
        c.InspectionPassed = req.InspectionPassed;
        if (!string.IsNullOrWhiteSpace(req.InspectionNotes)) c.ResolutionNotes = req.InspectionNotes.Trim();

        if (req.InspectionPassed)
        {
            c.Status = AfterSalesStatus.Approved;
            // Restock ONLY the specific returned OrderItem's variant & AffectedQty ONCE with InventoryMovement!
            if (req.RestoreStock && !c.StockRestored && c.OrderItemId.HasValue)
            {
                var origItem = await _db.OrderItems.FirstOrDefaultAsync(i => i.Id == c.OrderItemId.Value, ct);
                if (origItem?.VariantId is not null)
                {
                    var origVariant = await _db.ProductVariants.FindAsync(new object[] { origItem.VariantId.Value }, ct);
                    if (origVariant is not null)
                    {
                        origVariant.OnHandQty += c.AffectedQty;
                        _db.InventoryMovements.Add(new InventoryMovement
                        {
                            VariantId = origVariant.Id,
                            MovementType = InventoryMovementType.Restock,
                            QuantityDelta = c.AffectedQty,
                            OnHandAfter = origVariant.OnHandQty,
                            ReservedAfter = origVariant.ReservedQty,
                            BackorderUsedAfter = origVariant.BackorderUsedQty,
                            ReferenceType = "ExchangeCase",
                            ReferenceId = c.Id.ToString(),
                            Reason = $"Exchange return passed inspection & restocked ({c.AffectedQty} units)",
                            ActorUserId = sellerId
                        });
                        c.StockRestored = true;
                    }
                }
            }
        }
        else
        {
            // Failed inspection cancels the proposed replacement, not the original sale or verified receipts.
            // Exact hold identity is mandatory: another exchange for the same SKU/qty is independent.
            var hold = await LoadExactReplacementHoldAsync(c, ct);
            if (hold is not null && !hold.IsReleased)
            {
                var repVar = await _db.ProductVariants.FindAsync(new object[] { hold.VariantId }, ct)
                    ?? throw new DomainException("EXCHANGE_HOLD_RECONCILIATION_REQUIRED", "Replacement inventory needs reconciliation.", StatusCodes.Status409Conflict);
                if (repVar.ReservedQty < hold.Quantity)
                    throw new DomainException("EXCHANGE_HOLD_RECONCILIATION_REQUIRED", "Replacement reservation counter needs reconciliation.", StatusCodes.Status409Conflict);
                hold.IsReleased = true;
                repVar.ReservedQty -= hold.Quantity;
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    VariantId = repVar.Id, MovementType = InventoryMovementType.Release,
                    QuantityDelta = hold.Quantity, OnHandAfter = repVar.OnHandQty, ReservedAfter = repVar.ReservedQty,
                    BackorderUsedAfter = repVar.BackorderUsedQty, ReferenceType = "ExchangeCase", ReferenceId = c.Id.ToString(),
                    Reason = "Exchange return failed inspection; exact replacement hold released", ActorUserId = sellerId
                });
            }

            var order = await _db.Orders.SingleAsync(o => o.Id == c.OrderId, ct);
            if (c.PriceDeltaVnd > 0)
            {
                var delta = c.DeltaObligationId.HasValue ? await _db.PaymentObligations.SingleOrDefaultAsync(o => o.Id == c.DeltaObligationId.Value && o.OrderId == c.OrderId, ct) : null;
                if (delta is null || delta.AmountVnd != c.PriceDeltaVnd || order.TotalAmountVnd < c.PriceDeltaVnd)
                    throw new DomainException("EXCHANGE_DELTA_RECONCILIATION_REQUIRED", "Exchange payment obligation needs reconciliation.", StatusCodes.Status409Conflict);
                var verifiedAllocated = await (from allocation in _db.PaymentAllocations
                    join payment in _db.PaymentTransactions on allocation.PaymentTransactionId equals payment.Id
                    where allocation.PaymentObligationId == delta.Id && payment.Status == PaymentTransactionStatus.Verified
                    select allocation.AllocatedAmountVnd).SumAsync(ct);
                if (verifiedAllocated != delta.PaidAmountVnd || verifiedAllocated < 0 || verifiedAllocated > delta.AmountVnd)
                    throw new DomainException("EXCHANGE_DELTA_RECONCILIATION_REQUIRED", "Exchange payment allocation needs reconciliation.", StatusCodes.Status409Conflict);

                // Cancel remaining payable amount; retain fully-paid historical status and allocation evidence.
                if (delta.Status != ObligationStatus.Paid) delta.Status = ObligationStatus.Cancelled;
                order.TotalAmountVnd -= c.PriceDeltaVnd;
                order.UpdatedAtUtc = now;
                if (verifiedAllocated > 0)
                {
                    var reservedOrPaid = await _db.RefundRecords.Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected).SumAsync(r => r.AmountVnd, ct);
                    var refundable = Math.Max(0, order.PaidAmountVnd - reservedOrPaid);
                    var actualRefundReview = Math.Min(verifiedAllocated, refundable);
                    if (actualRefundReview < verifiedAllocated)
                        throw new DomainException("EXCHANGE_DELTA_RECONCILIATION_REQUIRED", "Existing refunds reserve some paid exchange delta; reconcile before rejecting inspection.", StatusCodes.Status409Conflict);
                    _db.RefundRecords.Add(new RefundRecord
                    {
                        OrderId = order.Id, AfterSalesCaseId = c.Id, IdempotencyKey = $"exchange-rejected-paid-delta:{c.Id:N}",
                        AmountVnd = actualRefundReview, Status = RefundStatus.PendingApproval, ExecutionMode = "Manual"
                    });
                }
            }
            else if (c.PriceDeltaVnd < 0)
            {
                var proposedRefund = await _db.RefundRecords.SingleOrDefaultAsync(r => r.IdempotencyKey == $"exchange-refund:{c.Id:N}" && r.OrderId == c.OrderId && r.AfterSalesCaseId == c.Id, ct);
                if (proposedRefund is null || proposedRefund.AmountVnd != Math.Abs(c.PriceDeltaVnd) ||
                    proposedRefund.Status is not (RefundStatus.PendingApproval or RefundStatus.Approved or RefundStatus.Rejected) ||
                    proposedRefund.ExecutedAtUtc.HasValue || !string.IsNullOrEmpty(proposedRefund.ExternalReference))
                    throw new DomainException("EXCHANGE_REFUND_RECONCILIATION_REQUIRED", "Proposed exchange refund has uncertain or completed payout evidence; reconcile first.", StatusCodes.Status409Conflict);
                proposedRefund.Status = RefundStatus.Rejected;
            }
            c.Status = AfterSalesStatus.Rejected;
        }

        c.UpdatedAtUtc = now;
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        var recipient = await _db.Orders.Where(o => o.Id == c.OrderId).Select(o => o.CustomerId).SingleAsync(ct);
        await CommerceNotifications.ToAccountAsync(_db, recipient, AppRoles.Customer, "N29", $"{c.Id}:inspection", "AfterSalesCase", c.Id.ToString(),
            $"/account/after-sales/{c.Id}", "Kết quả kiểm định hàng đổi", "Exchange return inspection updated", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToExchangeDto(c);
    }

    public async Task<ExchangeCaseDto> DispatchExchangeReplacementAsync(Guid caseId, string sellerId, CancellationToken ct)
    {
        var caseRef = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(caseRef.OrderId, ct);

        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.Exchange, ct)
            ?? throw new KeyNotFoundException("Exchange case not found.");

        if (c.ReplacementDispatchedAtUtc.HasValue || c.Status == AfterSalesStatus.Resolved)
            throw new DomainException("REPLACEMENT_ALREADY_DISPATCHED", "Exchange replacement has already been dispatched.", StatusCodes.Status409Conflict);

        if (c.CustomerAcceptedExchangeQuote != true)
            throw new DomainException("EXCHANGE_QUOTE_NOT_ACCEPTED", "Customer must accept the exchange quote before replacement dispatch.", StatusCodes.Status409Conflict);

        if (!c.ReturnReceivedAtUtc.HasValue || !c.InspectionPassed)
            throw new DomainException("RETURN_INSPECTION_REQUIRED", "Returned item must be received and pass inspection before dispatching replacement.", StatusCodes.Status409Conflict);

        if (c.PriceDeltaVnd > 0)
        {
            var ob = c.DeltaObligationId.HasValue ? await _db.PaymentObligations.SingleOrDefaultAsync(o => o.Id == c.DeltaObligationId.Value && o.OrderId == c.OrderId, ct) : null;
            if (ob is null || ob.Status != ObligationStatus.Paid)
            {
                throw new DomainException("EXCHANGE_DELTA_UNPAID", "Positive exchange price difference must be paid before dispatching replacement.", StatusCodes.Status409Conflict);
            }
        }

        if (!c.ReplacementVariantId.HasValue)
            throw new DomainException("EXCHANGE_NOT_PROPOSED", "No replacement variant configured.");

        var repVar = await _db.ProductVariants.FindAsync(new object[] { c.ReplacementVariantId.Value }, ct)
            ?? throw new KeyNotFoundException("Replacement variant not found.");

        var hold = await LoadExactReplacementHoldAsync(c, ct);
        if (hold is null || hold.IsReleased || hold.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            throw new DomainException("EXCHANGE_REPLACEMENT_HOLD_UNAVAILABLE", "The accepted replacement hold expired or is unavailable; reconcile before dispatch.", StatusCodes.Status409Conflict);
        if (repVar.ReservedQty < hold.Quantity || repVar.OnHandQty < c.AffectedQty)
            throw new DomainException("EXCHANGE_HOLD_RECONCILIATION_REQUIRED", "Replacement stock needs reconciliation.", StatusCodes.Status409Conflict);
        hold.IsCommitted = true;
        hold.IsDispatched = true;
        repVar.ReservedQty -= hold.Quantity;
        repVar.OnHandQty -= c.AffectedQty;
        _db.InventoryMovements.Add(new InventoryMovement
        {
            VariantId = repVar.Id,
            MovementType = InventoryMovementType.Dispatch,
            QuantityDelta = -c.AffectedQty,
            OnHandAfter = repVar.OnHandQty,
            ReservedAfter = repVar.ReservedQty,
            BackorderUsedAfter = repVar.BackorderUsedQty,
            ReferenceType = "ExchangeCase",
            ReferenceId = c.Id.ToString(),
            Reason = $"Physical dispatch of exchange replacement ({c.AffectedQty} units)",
            ActorUserId = sellerId
        });

        c.ReplacementDispatchedAtUtc = DateTimeOffset.UtcNow;
        c.Status = AfterSalesStatus.Resolved;
        c.UpdatedAtUtc = c.ReplacementDispatchedAtUtc.Value;
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        var recipient = await _db.Orders.Where(o => o.Id == c.OrderId).Select(o => o.CustomerId).SingleAsync(ct);
        await CommerceNotifications.ToAccountAsync(_db, recipient, AppRoles.Customer, "N29", $"{c.Id}:replacement-dispatched", "AfterSalesCase", c.Id.ToString(),
            $"/account/after-sales/{c.Id}", "Sản phẩm thay thế đã được gửi", "Replacement dispatched", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToExchangeDto(c);
    }

    private async Task<StockReservation?> LoadExactReplacementHoldAsync(AfterSalesCase c, CancellationToken ct)
    {
        if (!c.ReplacementStockReservationId.HasValue)
        {
            // Legacy rows have no causal reservation identifier. Never release/dispatch a possibly unrelated hold.
            // A rejection can proceed if no matching active hold remains; dispatch still requires an exact hold.
            if (await _db.StockReservations.AnyAsync(r => r.OrderId == c.OrderId && r.VariantId == c.ReplacementVariantId &&
                    r.Quantity == c.AffectedQty && !r.IsReleased && !r.IsDispatched && !r.IsCommitted, ct))
                throw new DomainException("EXCHANGE_HOLD_RECONCILIATION_REQUIRED", "Legacy exchange has unlinked active replacement stock; reconcile the exact hold first.", StatusCodes.Status409Conflict);
            return null;
        }
        var hold = await _db.StockReservations.SingleOrDefaultAsync(r => r.Id == c.ReplacementStockReservationId.Value, ct);
        if (hold is null || hold.OrderId != c.OrderId || hold.VariantId != c.ReplacementVariantId || hold.Quantity != c.AffectedQty ||
            hold.IsBackorderAllocation || hold.IsCommitted || hold.IsDispatched)
            throw new DomainException("EXCHANGE_HOLD_RECONCILIATION_REQUIRED", "Linked replacement hold needs reconciliation.", StatusCodes.Status409Conflict);
        return hold;
    }

    private async Task AcquireOrderLockAsync(Guid orderId, CancellationToken ct)
    {
        var bytes = orderId.ToByteArray();
        var lockKey = BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    // --- 3. Immutable Original Review + Max 1 Supplement within 90d + Media-Only Moderation & Appeal (C25 / C40) ---
    public async Task<ReviewDetailExtendedDto> AddReviewSupplementAsync(Guid reviewId, string customerId, AddReviewSupplementRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var r = await _db.ProductReviews.FindAsync(new object[] { reviewId }, ct)
            ?? throw new KeyNotFoundException("Review not found.");
        if (r.CustomerId != customerId)
            throw new UnauthorizedAccessException("Only the original review author may add a follow-up supplement.");
        if (r.SupplementedAtUtc.HasValue)
            throw new DomainException("SUPPLEMENT_ALREADY_USED", "Only one follow-up supplement is allowed per review.", StatusCodes.Status409Conflict);
        if (DateTimeOffset.UtcNow > r.CreatedAtUtc.AddDays(90))
            throw new DomainException("SUPPLEMENT_WINDOW_EXPIRED", "Follow-up supplements must be submitted within 90 days of the original review.");

        // Original Rating and Comment remain 100% immutable!
        var media = (req.SupplementMediaIds ?? new List<Guid>()).Distinct().ToList();
        if (media.Count > 10) throw new DomainException("TOO_MANY_ATTACHMENTS", "At most ten review images.");
        if (media.Count > 0 && !r.AllowPublicCustomPhoto && await _db.Orders.AnyAsync(o => o.Id == r.OrderId && o.HasCustomItems, ct))
            throw new DomainException("CUSTOM_PHOTO_CONSENT_REQUIRED", "Publishing custom-product photos requires explicit consent.");
        await PrivateMediaBinding.BindAsync(_db, media, customerId, r.Id, MediaAccessScope.PublicReview, true, ct);
        r.SupplementComment = req.SupplementComment.Trim();
        r.SupplementMediaIdsJson = req.SupplementMediaIds is { Count: > 0 } ? JsonSerializer.Serialize(req.SupplementMediaIds) : null;
        r.SupplementedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToReviewExtDto(r);
    }

    public async Task<ReviewDetailExtendedDto> ModerateReviewAsync(Guid reviewId, string sellerId, ModerateReviewRequest req, CancellationToken ct)
    {
        var r = await _db.ProductReviews.FindAsync(new object[] { reviewId }, ct)
            ?? throw new KeyNotFoundException("Review not found.");
        if (req.HideEntireReview && (string.IsNullOrWhiteSpace(req.ReasonCode) || !new[] { "PrivacyViolation", "Harassment", "Spam", "UnlawfulContent", "Fraud" }.Contains(req.ReasonCode, StringComparer.Ordinal)))
            throw new DomainException("REVIEW_MODERATION_REASON_REQUIRED", "Full review hiding requires a specific policy violation; negative rating alone is not a reason.", StatusCodes.Status409Conflict);
        r.IsHidden = req.HideEntireReview;
        r.IsMediaHidden = req.HideMediaOnly;
        r.ModerationReason = req.Reason.Trim();
        var reports = await _db.ReviewReports.Where(rep => rep.ReviewId == reviewId && !rep.Resolved).ToListAsync(ct);
        foreach (var rep in reports) rep.Resolved = true;
        await CommerceNotifications.ToAccountAsync(_db, r.CustomerId, AppRoles.Customer, "N29", $"{r.Id}:moderation:{Guid.NewGuid():N}", "ProductReview", r.Id.ToString(),
            "/account/reviews", "Trạng thái kiểm duyệt đánh giá thay đổi", "Review moderation status updated", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        return ToReviewExtDto(r);
    }

    public async Task<ReviewDetailExtendedDto> AppealReviewModerationAsync(Guid reviewId, string customerId, AppealReviewModerationRequest req, CancellationToken ct)
    {
        var r = await _db.ProductReviews.FindAsync(new object[] { reviewId }, ct)
            ?? throw new KeyNotFoundException("Review not found.");
        if (r.CustomerId != customerId)
            throw new UnauthorizedAccessException("Only the review author may appeal moderation.");
        if (!r.IsHidden && !r.IsMediaHidden)
            throw new DomainException("REVIEW_NOT_MODERATED", "This review is not currently moderated.");

        r.AppealNotes = req.AppealNotes.Trim();
        r.AppealedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N28", $"{r.Id}:appeal:{r.AppealedAtUtc:O}", "ProductReview", r.Id.ToString(),
            "/seller/reviews", "Khách hàng khiếu nại kiểm duyệt đánh giá", "Review moderation appeal received", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        return ToReviewExtDto(r);
    }

    private static AddressAmendmentDto ToAddressAmendmentDto(AddressAmendmentRequest a)
    {
        var affected = JsonSerializer.Deserialize<List<Guid>>(a.AffectedShipmentIdsJson) ?? new List<Guid>();
        return new(a.Id, a.OrderId, a.TargetShipmentId, a.VersionNumber, affected,
            a.NewRecipientName, a.NewRecipientPhone, a.NewProvinceCode, a.NewWardCode,
            a.NewStreetLine, a.ShippingFeeDeltaVnd, a.Status, a.SellerNotes, a.ReviewedAtUtc,
            a.CustomerResponseDeadlineUtc, a.CustomerAccepted, a.CustomerRespondedAtUtc,
            a.DeltaObligationId, a.DecreaseRefundId, a.CreatedAtUtc);
    }

    private static ExchangeCaseDto ToExchangeDto(AfterSalesCase c) =>
        new(c.Id, c.OrderId, c.OrderItemId, c.AffectedQty, c.Status, c.FeeResponsibility, c.Reason,
            c.OldItemCreditVnd, c.ReplacementVariantId, c.ReplacementUnitPriceVnd, c.SellerDiscountVnd,
            c.PriceDeltaVnd, c.DeltaObligationId, c.CustomerAcceptedExchangeQuote, c.InspectionPassed,
            c.ReturnReceivedAtUtc, c.ReplacementDispatchedAtUtc, c.CreatedAtUtc, c.ExchangeQuoteVersion, JsonSerializer.Deserialize<List<ExchangeQuoteHistoryItem>>(c.ExchangeQuoteHistoryJson ?? "[]"));

    private static ReviewDetailExtendedDto ToReviewExtDto(ProductReview r) =>
        new(r.Id, r.ProductId, r.OrderId, r.Rating, r.Comment, r.SupplementComment, r.SupplementedAtUtc,
            r.IsHidden, r.IsMediaHidden, r.ModerationReason, r.AppealNotes, r.AppealedAtUtc, r.CreatedAtUtc);
}
