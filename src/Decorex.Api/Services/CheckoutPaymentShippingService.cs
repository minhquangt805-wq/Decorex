using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class CheckoutPaymentShippingService
{
    private readonly AppDbContext _db;
    private readonly IPaymentProvider _paymentProvider;
    private readonly IShippingProvider _shippingProvider;
    private readonly IHubContext<CommerceHub> _hub;

    public CheckoutPaymentShippingService(
        AppDbContext db,
        IPaymentProvider paymentProvider,
        IShippingProvider shippingProvider,
        IHubContext<CommerceHub> hub)
    {
        _db = db;
        _paymentProvider = paymentProvider;
        _shippingProvider = shippingProvider;
        _hub = hub;
    }

    // --- Cart ---
    public async Task<CartDto> GetCartAsync(string customerId, CancellationToken ct)
    {
        var cart = await _db.Carts
            .Include(c => c.Items)
            .ThenInclude(i => i.Variant)
            .ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);

        if (cart is null)
        {
            cart = new Cart { CustomerId = customerId };
            _db.Carts.Add(cart);
            await _db.SaveChangesAsync(ct);
        }

        return ToCartDto(cart);
    }

    public async Task<CartDto> AddCartItemAsync(string customerId, AddCartItemRequest req, CancellationToken ct)
    {
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == req.VariantId && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Product variant not found.");

        if (!variant.Product.IsPublished || variant.Product.IsDiscontinued)
        {
            throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "Draft, hidden, or discontinued products cannot be added to the cart.");
        }

        if (variant.Product.Kind == ProductKind.CustomTemplate)
        {
            throw new DomainException("CUSTOM_REQUIRES_QUOTE", "Custom design items must go through a Custom Design Request and Quote before checkout.");
        }

        var availability = variant.ComputeAvailability();
        if (availability == ProductAvailabilityStatus.Unavailable)
        {
            throw new DomainException("OUT_OF_STOCK", $"Variant {variant.Sku} is currently unavailable.");
        }

        var cart = await _db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is null)
        {
            cart = new Cart { CustomerId = customerId };
            _db.Carts.Add(cart);
        }

        var existing = cart.Items.FirstOrDefault(i => i.VariantId == variant.Id);
        if (existing is null)
        {
            _db.CartItems.Add(new CartItem { CartId = cart.Id, VariantId = variant.Id, Quantity = req.Quantity });
        }
        else
        {
            existing.Quantity += req.Quantity;
        }
        cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetCartAsync(customerId, ct);
    }

    public async Task<CartDto> RemoveCartItemAsync(string customerId, Guid itemId, CancellationToken ct)
    {
        var cart = await _db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is not null)
        {
            var item = cart.Items.FirstOrDefault(i => i.Id == itemId);
            if (item is not null)
            {
                _db.CartItems.Remove(item);
                await _db.SaveChangesAsync(ct);
            }
        }
        return await GetCartAsync(customerId, ct);
    }

    // --- Checkout Preview & Place Order ---
    public async Task<CheckoutPreviewResponse> PreviewCheckoutAsync(string customerId, CheckoutPreviewRequest req, CancellationToken ct)
    {
        var settings = await EnsureStoreReadyForCheckoutAsync(ct);
        var address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        var (cart, customRequest, customQuote) = await LoadCheckoutSourcesAsync(customerId, req.AcceptedCustomRequestId, ct);

        var subtotal = cart.Items.Sum(i => i.Variant.PriceVnd * i.Quantity) + (customQuote?.ItemPriceVnd ?? 0);
        var (_, discountVnd) = await ValidateVoucherAsync(customerId, req.VoucherCode, subtotal, ct);

        var totalWeight = cart.Items.Sum(i => (i.Variant.PackingProfile?.WeightGrams ?? 400) * i.Quantity) + (customQuote is not null ? 500 : 0);
        var shippingQuote = await _shippingProvider.GetQuoteAsync(new ShippingQuoteRequest(
            settings.PickupProvinceCode!, settings.PickupWardCode!, address.ProvinceCode, address.WardCode,
            Math.Max(200, totalWeight), 0), ct);

        var shipmentGroups = req.DeliveryMode == DeliveryMode.Split && HasMixedFulfillment(cart, customQuote) ? 2 : 1;
        var shippingFee = shippingQuote.FeeVnd * shipmentGroups;
        if (customQuote is not null && cart.Items.Count == 0)
        {
            shippingFee = customQuote.EstimatedShippingVnd;
        }

        var total = subtotal - discountVnd + shippingFee;
        var (immediateOnline, codBalance) = ComputePaymentSplit(settings, cart, customQuote, total, req.PreferCodForRemainingBalance);

        return new CheckoutPreviewResponse(
            subtotal, discountVnd, shippingFee, total, immediateOnline, codBalance,
            HasEstimatedCustomShipping: customQuote is not null,
            shippingQuote.ProviderName, shippingQuote.IsSimulated, shippingQuote.ExpiresAtUtc);
    }

    public async Task<OrderDetailDto> PlaceOrderAsync(string customerId, PlaceOrderRequest req, CancellationToken ct)
    {
        var settings = await EnsureStoreReadyForCheckoutAsync(ct);
        var address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        var province = await _db.LocalityProvinces.FindAsync(new object[] { address.ProvinceCode }, ct);
        var ward = await _db.LocalityWards.FindAsync(new object[] { address.WardCode }, ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // ADR-02 deterministic transaction-scoped PostgreSQL lock preventing concurrent stock/voucher overselling
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);

        var (cart, customRequest, customQuote) = await LoadCheckoutSourcesAsync(customerId, req.AcceptedCustomRequestId, ct);
        var subtotal = cart.Items.Sum(i => i.Variant.PriceVnd * i.Quantity) + (customQuote?.ItemPriceVnd ?? 0);
        var (voucher, discountVnd) = await ValidateVoucherAsync(customerId, req.VoucherCode, subtotal, ct);

        var totalWeight = cart.Items.Sum(i => (i.Variant.PackingProfile?.WeightGrams ?? 400) * i.Quantity) + (customQuote is not null ? 500 : 0);
        var shippingQuote = await _shippingProvider.GetQuoteAsync(new ShippingQuoteRequest(
            settings.PickupProvinceCode!, settings.PickupWardCode!, address.ProvinceCode, address.WardCode,
            Math.Max(200, totalWeight), 0), ct);

        var isSplit = req.DeliveryMode == DeliveryMode.Split && HasMixedFulfillment(cart, customQuote);
        var shippingFee = customQuote is not null && cart.Items.Count == 0
            ? customQuote.EstimatedShippingVnd
            : shippingQuote.FeeVnd * (isSplit ? 2 : 1);

        var total = subtotal - discountVnd + shippingFee;
        var (immediateOnline, codBalance) = ComputePaymentSplit(settings, cart, customQuote, total, req.PreferCodForRemainingBalance);

        var orderNumber = $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var order = new Order
        {
            OrderNumber = orderNumber,
            CustomerId = customerId,
            Status = immediateOnline > 0 ? OrderStatus.PendingPayment : OrderStatus.Confirmed,
            DeliveryMode = isSplit ? DeliveryMode.Split : DeliveryMode.Combined,
            HasCustomItems = customQuote is not null,
            HasBackorderItems = cart.Items.Any(i => i.Variant.OnHandQty - i.Variant.ReservedQty < i.Quantity),
            RecipientName = address.RecipientName,
            RecipientPhone = address.PhoneNumber,
            ProvinceCode = address.ProvinceCode,
            ProvinceNameSnapshot = province?.NameVi ?? address.ProvinceCode,
            WardCode = address.WardCode,
            WardNameSnapshot = ward?.NameVi ?? address.WardCode,
            StreetLineSnapshot = address.StreetLine,
            SubtotalVnd = subtotal,
            VoucherDiscountVnd = discountVnd,
            AppliedVoucherCode = voucher?.Code,
            AgreedShippingFeeVnd = shippingFee,
            TotalAmountVnd = total,
            PolicySnapshotJson = JsonSerializer.Serialize(new
            {
                settings.CodEnabled,
                settings.MaxCodAmountVnd,
                settings.MadeToOrderDepositPercent,
                settings.CustomOrderDepositPercent,
                settings.PaymentHoldMinutes
            })
        };

        // Build order items + atomic stock/backorder reservation
        var rawLines = new List<(OrderItem Item, long RawLineTotal)>();
        foreach (var ci in cart.Items.OrderBy(i => i.VariantId))
        {
            var v = ci.Variant;
            var available = v.OnHandQty - v.ReservedQty;
            var isBackorder = available < ci.Quantity;

            if (!isBackorder)
            {
                v.ReservedQty += ci.Quantity;
                _db.StockReservations.Add(new StockReservation
                {
                    OrderId = order.Id,
                    VariantId = v.Id,
                    Quantity = ci.Quantity,
                    IsBackorderAllocation = false,
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(settings.PaymentHoldMinutes)
                });
            }
            else if (v.AllowBackorder && (v.BackorderCapacityLimit - v.BackorderUsedQty) >= ci.Quantity)
            {
                var currentGlobalBackorders = await _db.ProductVariants.SumAsync(x => x.BackorderUsedQty, ct);
                if (settings.GlobalBackorderCapacityLimit > 0 && currentGlobalBackorders + ci.Quantity > settings.GlobalBackorderCapacityLimit)
                {
                    throw new DomainException("GLOBAL_BACKORDER_CAPACITY_EXCEEDED",
                        $"Store global backorder capacity ({settings.GlobalBackorderCapacityLimit}) has been reached.");
                }

                v.BackorderUsedQty += ci.Quantity;
                _db.StockReservations.Add(new StockReservation
                {
                    OrderId = order.Id,
                    VariantId = v.Id,
                    Quantity = ci.Quantity,
                    IsBackorderAllocation = true,
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(settings.PaymentHoldMinutes)
                });
            }
            else
            {
                throw new DomainException("INSUFFICIENT_CAPACITY", $"Insufficient stock or backorder capacity for SKU {v.Sku}.");
            }

            var lineTotal = v.PriceVnd * ci.Quantity;
            rawLines.Add((new OrderItem
            {
                OrderId = order.Id,
                VariantId = v.Id,
                SkuSnapshot = v.Sku,
                ProductNameSnapshot = $"{v.Product.NameVi} - {v.NameVi}",
                IsBackorder = isBackorder,
                IsCustom = false,
                Quantity = ci.Quantity,
                UnitPriceVnd = v.PriceVnd
            }, lineTotal));
        }

        if (customRequest is not null && customQuote is not null)
        {
            rawLines.Add((new OrderItem
            {
                OrderId = order.Id,
                CustomRequestId = customRequest.Id,
                SkuSnapshot = $"CUSTOM-{customRequest.Id.ToString("N")[..6].ToUpperInvariant()}",
                ProductNameSnapshot = customRequest.Title,
                IsBackorder = false,
                IsCustom = true,
                Quantity = 1,
                UnitPriceVnd = customQuote.ItemPriceVnd
            }, customQuote.ItemPriceVnd));

            customRequest.Status = CustomRequestStatus.ConvertedToOrder;
            customRequest.ConvertedOrderId = order.Id;
        }

        // Largest-remainder integer VND voucher allocation
        AllocateDiscountLargestRemainder(rawLines, discountVnd);
        foreach (var (item, _) in rawLines) order.Items.Add(item);

        // Payment Obligations (separate fixed vs COD vs estimated custom shipping)
        if (immediateOnline > 0)
        {
            var payRef = $"DEC{orderNumber.Replace("-", "")}";
            var qr = await _paymentProvider.CreateQrIntentAsync(payRef, immediateOnline, ct);
            order.Obligations.Add(new PaymentObligation
            {
                OrderId = order.Id,
                Type = customQuote is not null || order.HasBackorderItems ? ObligationType.MadeToOrderDeposit : ObligationType.FixedBalance,
                Status = ObligationStatus.Pending,
                AmountVnd = immediateOnline,
                IsEstimateOnly = false,
                PaymentReference = payRef,
                QrCodePayload = qr.QrCodePayload,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(settings.PaymentHoldMinutes)
            });
        }

        if (codBalance > 0)
        {
            order.Obligations.Add(new PaymentObligation
            {
                OrderId = order.Id,
                Type = ObligationType.CodBalance,
                Status = ObligationStatus.Pending,
                AmountVnd = codBalance,
                IsEstimateOnly = customQuote is not null,
                PaymentReference = $"COD{orderNumber.Replace("-", "")}"
            });
        }

        // Shipments (Combined or Split)
        if (isSplit)
        {
            var feeEach = shippingFee / 2;
            order.Shipments.Add(new Shipment
            {
                OrderId = order.Id,
                ShipmentGroupLabel = "Stocked-Wave-1",
                AgreedCustomerFeeVnd = feeEach,
                CodExpectedVnd = 0,
                CodStatus = CodStatus.NotApplicable
            });
            order.Shipments.Add(new Shipment
            {
                OrderId = order.Id,
                ShipmentGroupLabel = "MadeToOrder-Custom-Wave-2",
                AgreedCustomerFeeVnd = shippingFee - feeEach,
                CodExpectedVnd = codBalance,
                CodStatus = codBalance > 0 ? CodStatus.PendingCollection : CodStatus.NotApplicable
            });
        }
        else
        {
            order.Shipments.Add(new Shipment
            {
                OrderId = order.Id,
                ShipmentGroupLabel = "Combined",
                AgreedCustomerFeeVnd = shippingFee,
                CodExpectedVnd = codBalance,
                CodStatus = codBalance > 0 ? CodStatus.PendingCollection : CodStatus.NotApplicable
            });
        }

        if (voucher is not null && discountVnd > 0)
        {
            voucher.UsedCount += 1;
            _db.VoucherRedemptions.Add(new VoucherRedemption
            {
                VoucherId = voucher.Id,
                OrderId = order.Id,
                CustomerId = customerId,
                DiscountAppliedVnd = discountVnd
            });
        }

        _db.Orders.Add(order);
        if (cart.Items.Count > 0)
        {
            _db.CartItems.RemoveRange(cart.Items);
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToOrderDto(order);
    }

    public async Task<PagedResult<OrderDetailDto>> ListOrdersAsync(string userId, string role, OrderStatus? status, int page, int pageSize, CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var q = _db.Orders
            .Include(o => o.Items)
            .Include(o => o.Obligations)
            .Include(o => o.Shipments)
            .AsQueryable();

        if (role == AppRoles.Customer)
        {
            q = q.Where(o => o.CustomerId == userId);
        }
        if (status.HasValue)
        {
            q = q.Where(o => o.Status == status.Value);
        }

        var total = await q.CountAsync(ct);
        var list = await q.OrderByDescending(o => o.CreatedAtUtc).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
        return PaginationHelper.Create(list.Select(ToOrderDto).ToList(), p, ps, total);
    }

    public async Task<OrderDetailDto> GetOrderAsync(Guid orderId, string userId, string role, CancellationToken ct)
    {
        var order = await LoadOrderFullAsync(orderId, ct);
        if (role == AppRoles.Customer && order.CustomerId != userId)
        {
            throw new UnauthorizedAccessException("Cannot access another customer's order.");
        }
        return ToOrderDto(order);
    }

    // --- SePay Webhook (Idempotent + Allocation + Unmatched Preservation) ---
    public async Task<WebhookProcessingResult> ProcessSePayWebhookAsync(
        string? authorizationHeader,
        SePayWebhookPayload payload,
        CancellationToken ct)
    {
        if (!_paymentProvider.VerifyWebhookSecret(authorizationHeader))
        {
            throw new DomainException("INVALID_WEBHOOK_SIGNATURE", "Webhook API key / signature verification failed.", StatusCodes.Status401Unauthorized);
        }

        if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase))
        {
            return new WebhookProcessingResult(true, false, "IgnoredOutboundTransfer", null, 0);
        }

        var existingEvent = await _db.WebhookEvents
            .FirstOrDefaultAsync(w => w.ProviderName == _paymentProvider.ProviderName && w.ExternalEventId == payload.Id, ct);
        if (existingEvent is not null)
        {
            return new WebhookProcessingResult(true, DuplicateIgnored: true, "DuplicateIgnored", null, 0);
        }

        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            _db.WebhookEvents.Add(new WebhookEvent
            {
                ProviderName = _paymentProvider.ProviderName,
                ExternalEventId = payload.Id,
                PayloadJson = JsonSerializer.Serialize(payload),
                Processed = true
            });
            await _db.SaveChangesAsync(ct);

            // Match payment reference inside transfer content
            var obligation = await _db.PaymentObligations
                .Where(ob => ob.Status == ObligationStatus.Pending || ob.Status == ObligationStatus.PartiallyPaid)
                .ToListAsync(ct);

            var matched = obligation.FirstOrDefault(ob =>
                payload.Content.Contains(ob.PaymentReference, StringComparison.OrdinalIgnoreCase));

            if (matched is null)
            {
                // Preserve unmatched incoming funds for Seller reconciliation (NEVER discard)
                _db.PaymentTransactions.Add(new PaymentTransaction
                {
                    OrderId = null,
                    ProviderName = _paymentProvider.ProviderName,
                    ProviderTransactionId = payload.Id,
                    PaymentReference = payload.Content,
                    AmountVnd = payload.TransferAmount,
                    Status = PaymentTransactionStatus.Unmatched,
                    IsSimulated = _paymentProvider.IsSimulated,
                    RawPayloadJson = JsonSerializer.Serialize(payload)
                });
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new WebhookProcessingResult(true, false, "PreservedAsUnmatched", null, 0);
            }

            var order = await LoadOrderFullAsync(matched.OrderId, ct);
            var paymentTx = new PaymentTransaction
            {
                OrderId = order.Id,
                ProviderName = _paymentProvider.ProviderName,
                ProviderTransactionId = payload.Id,
                PaymentReference = matched.PaymentReference,
                AmountVnd = payload.TransferAmount,
                Status = PaymentTransactionStatus.Verified,
                IsSimulated = _paymentProvider.IsSimulated,
                RawPayloadJson = JsonSerializer.Serialize(payload)
            };
            _db.PaymentTransactions.Add(paymentTx);

            var remainingOnObligation = Math.Max(0, matched.AmountVnd - matched.PaidAmountVnd);
            var alloc = Math.Min(payload.TransferAmount, remainingOnObligation);

            _db.PaymentAllocations.Add(new PaymentAllocation
            {
                PaymentTransactionId = paymentTx.Id,
                PaymentObligationId = matched.Id,
                AllocatedAmountVnd = alloc
            });

            matched.PaidAmountVnd += alloc;
            matched.Status = matched.PaidAmountVnd >= matched.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;
            order.PaidAmountVnd += payload.TransferAmount;

            if (order.Status == OrderStatus.PendingPayment && matched.Status == ObligationStatus.Paid)
            {
                order.Status = OrderStatus.Confirmed;
                var reservations = await _db.StockReservations.Where(r => r.OrderId == order.Id && !r.IsCommitted && !r.IsReleased).ToListAsync(ct);
                foreach (var r in reservations)
                {
                    r.IsCommitted = true;
                    if (!r.IsBackorderAllocation)
                    {
                        var variant = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
                        if (variant is not null)
                        {
                            variant.ReservedQty = Math.Max(0, variant.ReservedQty - r.Quantity);
                            variant.OnHandQty = Math.Max(0, variant.OnHandQty - r.Quantity);
                        }
                    }
                }
            }
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await _hub.Clients.Group($"user:{order.CustomerId}").SendAsync("OrderStatusChanged", new { order.Id, order.OrderNumber, order.Status }, ct);
            return new WebhookProcessingResult(true, false, matched.Status.ToString(), order.Id, alloc);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException pgEx && pgEx.SqlState == "23505")
        {
            return new WebhookProcessingResult(true, DuplicateIgnored: true, "DuplicateIgnored", null, 0);
        }
    }

    // --- Q04 Custom Shipping Adjustment (Requires Customer Approval) ---
    public async Task<PaymentObligationDto> ProposeCustomShippingAdjustmentAsync(Guid orderId, string sellerId, ProposeCustomShippingAdjustmentRequest req, CancellationToken ct)
    {
        var order = await LoadOrderFullAsync(orderId, ct);
        if (!order.HasCustomItems)
        {
            throw new DomainException("Q08_ORDINARY_SHIPPING_FIXED", "Ordinary catalog order shipping cannot be increased after checkout (Q08: Seller bears variance).");
        }

        var delta = req.NewShippingFeeVnd - order.AgreedShippingFeeVnd;
        if (delta <= 0)
        {
            throw new DomainException("INVALID_ADJUSTMENT", "Use shipping adjustment only when custom packed shipping increases above estimate.");
        }

        var ob = new PaymentObligation
        {
            OrderId = order.Id,
            Type = ObligationType.ShippingAdjustment,
            Status = ObligationStatus.AwaitingCustomerApproval,
            RevisionNumber = order.Obligations.Count + 1,
            AmountVnd = delta,
            IsEstimateOnly = false,
            PaymentReference = $"ADJ{order.OrderNumber.Replace("-", "")}R{order.Obligations.Count + 1}"
        };
        _db.PaymentObligations.Add(ob);
        await _db.SaveChangesAsync(ct);
        return ToObligationDto(ob);
    }

    public async Task<PaymentObligationDto> ApproveCustomShippingAdjustmentAsync(Guid orderId, Guid obligationId, string customerId, CancellationToken ct)
    {
        var order = await LoadOrderFullAsync(orderId, ct);
        if (order.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("Cannot approve adjustment on another customer's order.");
        }

        var ob = order.Obligations.FirstOrDefault(x => x.Id == obligationId && x.Type == ObligationType.ShippingAdjustment)
            ?? throw new KeyNotFoundException("Shipping adjustment obligation not found.");
        if (ob.Status != ObligationStatus.AwaitingCustomerApproval)
        {
            throw new DomainException("INVALID_STATE", "Adjustment is not awaiting customer approval.");
        }

        var qr = await _paymentProvider.CreateQrIntentAsync(ob.PaymentReference, ob.AmountVnd, ct);
        ob.Status = ObligationStatus.Pending;
        ob.QrCodePayload = qr.QrCodePayload;
        order.AgreedShippingFeeVnd += ob.AmountVnd;
        order.TotalAmountVnd += ob.AmountVnd;
        await _db.SaveChangesAsync(ct);
        return ToObligationDto(ob);
    }

    // --- Shipping Dispatch (GHN / Manual), Q08 Variance, Delivery & COD ---
    public async Task<ShipmentDto> DispatchShipmentAsync(Guid shipmentId, string sellerId, DispatchShipmentRequest req, CancellationToken ct)
    {
        var shipment = await _db.Shipments.Include(s => s.Events).FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        var settings = await _db.StoreSettings.FirstAsync(ct);

        if (order.Obligations.Any(o => o.Type == ObligationType.ShippingAdjustment && o.Status == ObligationStatus.AwaitingCustomerApproval))
        {
            throw new DomainException("PENDING_SHIPPING_APPROVAL", "Cannot dispatch shipment while a Q04 custom shipping adjustment awaits customer approval.");
        }
        if (order.Status is OrderStatus.PendingPayment or OrderStatus.Cancelled)
        {
            throw new DomainException("ORDER_NOT_READY_FOR_DISPATCH", $"Cannot dispatch shipment while order status is {order.Status}.");
        }
        if (shipment.Status is ShipmentStatus.Dispatched or ShipmentStatus.Delivered)
        {
            throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Shipment has already been dispatched.");
        }

        if (req.CarrierMode == CarrierMode.ManualAlternate && !settings.ManualAlternateCarrierEnabled)
        {
            throw new PrerequisiteMissingException(
                "Manual alternate carrier is disabled in store settings (O04).",
                new[] { "ManualAlternateCarrierEnabled" },
                "/seller/settings");
        }

        if (req.CarrierMode == CarrierMode.Ghn)
        {
            var dispatch = await _shippingProvider.CreateShipmentAsync(order.OrderNumber, new ShippingQuoteRequest(
                settings.PickupProvinceCode!, settings.PickupWardCode!, order.ProvinceCode, order.WardCode, 500, shipment.CodExpectedVnd), ct);
            shipment.CarrierMode = CarrierMode.Ghn;
            shipment.CarrierName = dispatch.ProviderName;
            shipment.TrackingCode = dispatch.TrackingCode;
            shipment.ActualCarrierFeeVnd = req.ActualCarrierFeeVnd ?? dispatch.ActualCarrierFeeVnd;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(req.ManualTrackingCode))
            {
                throw new DomainException("TRACKING_REQUIRED", "Manual tracking code is required.");
            }
            shipment.CarrierMode = CarrierMode.ManualAlternate;
            shipment.CarrierName = string.IsNullOrWhiteSpace(req.ManualCarrierName) ? "ManualCarrier" : req.ManualCarrierName.Trim();
            shipment.TrackingCode = req.ManualTrackingCode.Trim();
            shipment.ActualCarrierFeeVnd = req.ActualCarrierFeeVnd ?? shipment.AgreedCustomerFeeVnd;
        }

        // Q08: Seller bears ordinary shipping-cost variance; agreed customer shipping charge stays fixed!
        shipment.SellerVarianceVnd = (shipment.ActualCarrierFeeVnd ?? shipment.AgreedCustomerFeeVnd) - shipment.AgreedCustomerFeeVnd;
        shipment.Status = ShipmentStatus.Dispatched;
        shipment.DispatchedAtUtc = DateTimeOffset.UtcNow;
        _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = "DISPATCHED", Description = $"Dispatched via {shipment.CarrierName} ({shipment.TrackingCode})" });

        order.Status = order.Shipments.All(s => s.Status == ShipmentStatus.Dispatched || s.Status == ShipmentStatus.Delivered)
            ? OrderStatus.Shipped
            : OrderStatus.PartiallyShipped;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> MarkShipmentDeliveredAsync(Guid shipmentId, string sellerId, CancellationToken ct)
    {
        var shipment = await _db.Shipments.Include(s => s.Events).FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);

        shipment.Status = ShipmentStatus.Delivered;
        shipment.DeliveredAtUtc = DateTimeOffset.UtcNow;
        _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = "DELIVERED", Description = "Marked delivered." });
        if (order.Shipments.All(s => s.Status == ShipmentStatus.Delivered))
        {
            order.Status = OrderStatus.Delivered;
        }
        await _db.SaveChangesAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> CustomerConfirmReceiptAsync(Guid shipmentId, string customerId, CancellationToken ct)
    {
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        if (order.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("Cannot confirm receipt for another customer's order.");
        }

        shipment.CustomerConfirmedReceipt = true;
        if (shipment.Status == ShipmentStatus.Dispatched) shipment.Status = ShipmentStatus.Delivered;
        if (order.Shipments.All(s => s.CustomerConfirmedReceipt))
        {
            order.Status = OrderStatus.Completed;
        }
        await _db.SaveChangesAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> RecordCodCollectionAsync(Guid shipmentId, string sellerId, RecordCodCollectionRequest req, CancellationToken ct)
    {
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        if (shipment.CodExpectedVnd <= 0)
        {
            throw new DomainException("NO_COD_EXPECTED", "This shipment does not have a COD balance.");
        }
        if (shipment.CodStatus != CodStatus.PendingCollection)
        {
            throw new DomainException("COD_ALREADY_COLLECTED", $"COD collection cannot be recorded in status {shipment.CodStatus}.");
        }

        _db.CodCollections.Add(new CodCollection
        {
            ShipmentId = shipment.Id,
            CollectedAmountVnd = req.CollectedAmountVnd,
            EvidenceReference = req.EvidenceReference.Trim()
        });
        shipment.CodStatus = CodStatus.CollectedPendingRemittance;

        // Customer COD liability is satisfied upon verified courier collection (distinct from courier->seller remittance per FR-20)
        order.PaidAmountVnd += req.CollectedAmountVnd;
        var codOb = order.Obligations.FirstOrDefault(o => o.Type == ObligationType.CodBalance);
        if (codOb is not null)
        {
            codOb.PaidAmountVnd += req.CollectedAmountVnd;
            codOb.Status = codOb.PaidAmountVnd >= codOb.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;
        }
        await _db.SaveChangesAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> RecordCodRemittanceAsync(Guid shipmentId, string sellerId, RecordCodRemittanceRequest req, CancellationToken ct)
    {
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        if (shipment.CodStatus != CodStatus.CollectedPendingRemittance)
        {
            throw new DomainException("COD_NOT_COLLECTED", "COD collection must be recorded before courier remittance.");
        }

        _db.CodRemittances.Add(new CodRemittance
        {
            ShipmentId = shipment.Id,
            RemittedAmountVnd = req.RemittedAmountVnd,
            BankReference = req.BankReference.Trim()
        });
        shipment.CodStatus = CodStatus.Remitted;
        await _db.SaveChangesAsync(ct);
        return ToShipmentDto(shipment);
    }

    // --- After-Sales & Refunds (Inspection-Gated Restock + Refund Cap) ---
    public async Task<AfterSalesCaseDto> OpenAfterSalesCaseAsync(string userId, string role, OpenAfterSalesCaseRequest req, CancellationToken ct)
    {
        var order = await LoadOrderFullAsync(req.OrderId, ct);
        if (role == AppRoles.Customer && order.CustomerId != userId)
        {
            throw new UnauthorizedAccessException("Cannot open a case for another customer's order.");
        }

        var c = new AfterSalesCase
        {
            OrderId = order.Id,
            OpenedByUserId = userId,
            Type = req.Type,
            Status = AfterSalesStatus.Open,
            Reason = req.Reason.Trim()
        };
        _db.AfterSalesCases.Add(c);
        await _db.SaveChangesAsync(ct);
        return ToCaseDto(c);
    }

    public async Task<AfterSalesCaseDto> ResolveAfterSalesCaseAsync(Guid caseId, string sellerId, ResolveAfterSalesCaseRequest req, CancellationToken ct)
    {
        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId, ct)
            ?? throw new KeyNotFoundException("After-sales case not found.");
        var order = await LoadOrderFullAsync(c.OrderId, ct);

        c.Status = req.NewStatus;
        c.InspectionPassed = req.InspectionPassed;
        c.ResolutionNotes = req.ResolutionNotes?.Trim();
        c.UpdatedAtUtc = DateTimeOffset.UtcNow;

        // Restocking ONLY after inspection passed (A05)
        if (req.RestoreStockIfEligible && req.InspectionPassed && !c.StockRestored)
        {
            foreach (var item in order.Items.Where(i => i.VariantId.HasValue && !i.IsCustom))
            {
                var variant = await _db.ProductVariants.FindAsync(new object[] { item.VariantId!.Value }, ct);
                if (variant is not null)
                {
                    variant.OnHandQty += item.Quantity;
                }
            }
            c.StockRestored = true;
        }

        if (c.Type == AfterSalesType.Cancellation && req.NewStatus == AfterSalesStatus.Approved)
        {
            order.Status = OrderStatus.Cancelled;
            var activeRes = await _db.StockReservations.Where(r => r.OrderId == order.Id && !r.IsCommitted && !r.IsReleased).ToListAsync(ct);
            foreach (var r in activeRes)
            {
                var v = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
                if (v is not null)
                {
                    if (r.IsBackorderAllocation) v.BackorderUsedQty = Math.Max(0, v.BackorderUsedQty - r.Quantity);
                    else v.ReservedQty = Math.Max(0, v.ReservedQty - r.Quantity);
                }
                r.IsReleased = true;
            }
        }

        await _db.SaveChangesAsync(ct);
        return ToCaseDto(c);
    }

    public async Task<RefundRecordDto> CreateAndExecuteRefundAsync(string sellerId, CreateRefundRequest req, CancellationToken ct)
    {
        var existing = await _db.RefundRecords.FirstOrDefaultAsync(r => r.IdempotencyKey == req.IdempotencyKey.Trim(), ct);
        if (existing is not null)
        {
            return ToRefundDto(existing);
        }

        var order = await LoadOrderFullAsync(req.OrderId, ct);
        var refundableBalance = order.PaidAmountVnd - order.RefundedAmountVnd;
        if (req.AmountVnd > refundableBalance)
        {
            throw new DomainException("REFUND_EXCEEDS_PAID_BALANCE",
                $"Requested refund ({req.AmountVnd} VND) exceeds refundable balance ({refundableBalance} VND).");
        }

        // Q11 honesty: Manual refunds start as Approved (awaiting bank transfer proof), never faking instant bank payout
        var isManual = string.Equals(req.ExecutionMode, "Manual", StringComparison.OrdinalIgnoreCase);
        var refund = new RefundRecord
        {
            OrderId = order.Id,
            AfterSalesCaseId = req.AfterSalesCaseId,
            IdempotencyKey = req.IdempotencyKey.Trim(),
            AmountVnd = req.AmountVnd,
            Status = isManual ? RefundStatus.Approved : RefundStatus.Executed,
            ExecutionMode = req.ExecutionMode,
            ExternalReference = isManual ? null : $"REF-SIM-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
            ApprovedByUserId = sellerId,
            ExecutedAtUtc = isManual ? null : DateTimeOffset.UtcNow
        };
        _db.RefundRecords.Add(refund);
        order.RefundedAmountVnd += req.AmountVnd;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToRefundDto(refund);
    }

    public async Task<RefundRecordDto> ConfirmManualRefundPayoutAsync(Guid refundId, string externalReference, CancellationToken ct)
    {
        var refund = await _db.RefundRecords.FirstOrDefaultAsync(r => r.Id == refundId, ct)
            ?? throw new KeyNotFoundException("Refund record not found.");
        if (refund.Status != RefundStatus.Approved)
        {
            throw new DomainException("INVALID_REFUND_STATE", "Only Approved refunds can be marked as executed with payout proof.");
        }
        refund.Status = RefundStatus.Executed;
        refund.ExternalReference = externalReference.Trim();
        refund.ExecutedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToRefundDto(refund);
    }

    // --- Helpers ---
    private async Task<StoreSettings> EnsureStoreReadyForCheckoutAsync(CancellationToken ct)
    {
        var s = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        var missing = new List<string>();
        if (s is null || string.IsNullOrWhiteSpace(s.PickupProvinceCode) || string.IsNullOrWhiteSpace(s.PickupWardCode))
            missing.Add("StorePickupLocality");
        if (s is null || s.IsStorePaused)
            missing.Add("StoreActive");

        if (missing.Count > 0)
        {
            throw new PrerequisiteMissingException(
                "Store is paused or missing pickup locality configuration.",
                missing,
                "/seller/settings");
        }
        return s!;
    }

    private async Task<CustomerAddress> LoadValidatedCustomerAddressAsync(string customerId, Guid addressId, CancellationToken ct)
    {
        var addr = await _db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct);
        if (addr is null)
        {
            throw new PrerequisiteMissingException(
                "A valid Vietnam delivery address (Province/Ward) is required before checkout.",
                new[] { "CustomerAddress" },
                "/account/addresses");
        }
        return addr;
    }

    private async Task<(Cart Cart, CustomDesignRequest? CustomReq, CustomQuote? Quote)> LoadCheckoutSourcesAsync(
        string customerId, Guid? customRequestId, CancellationToken ct)
    {
        var cart = await _db.Carts
            .Include(c => c.Items).ThenInclude(i => i.Variant).ThenInclude(v => v.Product)
            .Include(c => c.Items).ThenInclude(i => i.Variant).ThenInclude(v => v.PackingProfile)
            .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct)
            ?? new Cart { CustomerId = customerId };

        CustomDesignRequest? customReq = null;
        CustomQuote? customQuote = null;
        if (customRequestId.HasValue)
        {
            customReq = await _db.CustomDesignRequests.Include(r => r.Quotes)
                .FirstOrDefaultAsync(r => r.Id == customRequestId.Value && r.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Custom design request not found.");
            if (customReq.ConvertedOrderId.HasValue)
            {
                throw new DomainException("CUSTOM_QUOTE_ALREADY_CONVERTED", "This custom design request has already been converted to an order.", StatusCodes.Status409Conflict);
            }
            customQuote = customReq.Quotes.OrderByDescending(q => q.VersionNumber).FirstOrDefault(q => q.IsAcceptedByCustomer)
                ?? throw new DomainException("CUSTOM_QUOTE_NOT_ACCEPTED", "Custom design request does not have an accepted quote.");
        }

        if (cart.Items.Count == 0 && customQuote is null)
        {
            throw new DomainException("EMPTY_CHECKOUT", "Cart is empty and no accepted custom quote was specified.");
        }

        return (cart, customReq, customQuote);
    }

    private async Task<(Voucher? Voucher, long DiscountVnd)> ValidateVoucherAsync(string customerId, string? code, long subtotalVnd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return (null, 0);
        var normalized = code.Trim().ToUpperInvariant();
        var v = await _db.Vouchers.FirstOrDefaultAsync(x => x.Code == normalized && x.IsActive, ct)
            ?? throw new DomainException("INVALID_VOUCHER", $"Voucher '{normalized}' is invalid or inactive.");

        var now = DateTimeOffset.UtcNow;
        if (now < v.StartsAtUtc || now > v.ExpiresAtUtc || v.UsedCount >= v.UsageLimit)
        {
            throw new DomainException("VOUCHER_UNAVAILABLE", $"Voucher '{normalized}' is expired or fully redeemed.");
        }
        if (subtotalVnd < v.MinOrderSubtotalVnd)
        {
            throw new DomainException("VOUCHER_MIN_SPEND", $"Minimum subtotal of {v.MinOrderSubtotalVnd} VND required.");
        }

        if (!string.IsNullOrWhiteSpace(v.RequiredTierCode))
        {
            var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var netSpend = await _db.Orders
                .Where(o => o.CustomerId == customerId && o.CreatedAtUtc >= monthStart && o.Status != OrderStatus.Cancelled)
                .SumAsync(o => (long?)(o.PaidAmountVnd - o.RefundedAmountVnd), ct) ?? 0;
            var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);
            var requiredRule = rules.FirstOrDefault(r => string.Equals(r.Code, v.RequiredTierCode, StringComparison.OrdinalIgnoreCase));
            var customerRule = rules.LastOrDefault(r => netSpend >= r.MinMonthlySpendVnd);
            if (requiredRule is not null && (customerRule is null || customerRule.DisplayOrder < requiredRule.DisplayOrder))
            {
                throw new DomainException("VOUCHER_TIER_REQUIRED",
                    $"Voucher '{normalized}' requires membership tier '{v.RequiredTierCode}'.");
            }
        }

        long discount = v.DiscountType == VoucherDiscountType.FixedVnd
            ? v.DiscountValue
            : (subtotalVnd * v.DiscountValue) / 100;
        if (v.MaxDiscountVnd.HasValue) discount = Math.Min(discount, v.MaxDiscountVnd.Value);
        discount = Math.Min(discount, subtotalVnd);
        return (v, discount);
    }

    private static bool HasMixedFulfillment(Cart cart, CustomQuote? customQuote)
    {
        var hasStocked = cart.Items.Any(i => i.Variant.OnHandQty - i.Variant.ReservedQty >= i.Quantity);
        var hasDelayed = customQuote is not null || cart.Items.Any(i => i.Variant.OnHandQty - i.Variant.ReservedQty < i.Quantity);
        return hasStocked && hasDelayed;
    }

    private static (long ImmediateOnlineVnd, long CodBalanceVnd) ComputePaymentSplit(
        StoreSettings s, Cart cart, CustomQuote? customQuote, long totalVnd, bool preferCod)
    {
        long requiredDeposit = 0;
        if (customQuote is not null) requiredDeposit += customQuote.DepositRequiredVnd;

        var backorderSubtotal = cart.Items
            .Where(i => i.Variant.OnHandQty - i.Variant.ReservedQty < i.Quantity)
            .Sum(i => i.Variant.PriceVnd * i.Quantity);
        if (backorderSubtotal > 0)
        {
            requiredDeposit += (backorderSubtotal * s.MadeToOrderDepositPercent) / 100;
        }

        if (!preferCod || !s.CodEnabled)
        {
            // If custom shipping is estimate-only, collect deposit now if configured; otherwise full fixed amount
            return (totalVnd, 0);
        }

        var remainingForCod = Math.Max(0, totalVnd - requiredDeposit);
        if (remainingForCod > s.MaxCodAmountVnd)
        {
            var excess = remainingForCod - s.MaxCodAmountVnd;
            return (requiredDeposit + excess, s.MaxCodAmountVnd);
        }
        return (requiredDeposit, remainingForCod);
    }

    private static void AllocateDiscountLargestRemainder(List<(OrderItem Item, long RawLineTotal)> lines, long totalDiscount)
    {
        var totalRaw = lines.Sum(l => l.RawLineTotal);
        if (totalDiscount <= 0 || totalRaw <= 0)
        {
            foreach (var (item, raw) in lines)
            {
                item.AllocatedDiscountVnd = 0;
                item.NetLineTotalVnd = raw;
            }
            return;
        }

        long allocatedSum = 0;
        var remainders = new List<(int Index, long Remainder)>();
        for (int i = 0; i < lines.Count; i++)
        {
            var exactNumerator = totalDiscount * lines[i].RawLineTotal;
            var floor = exactNumerator / totalRaw;
            var rem = exactNumerator % totalRaw;
            lines[i].Item.AllocatedDiscountVnd = floor;
            allocatedSum += floor;
            remainders.Add((i, rem));
        }

        var leftover = totalDiscount - allocatedSum;
        foreach (var entry in remainders.OrderByDescending(r => r.Remainder).Take((int)leftover))
        {
            lines[entry.Index].Item.AllocatedDiscountVnd += 1;
        }

        foreach (var (item, raw) in lines)
        {
            item.NetLineTotalVnd = raw - item.AllocatedDiscountVnd;
        }
    }

    private async Task<Order> LoadOrderFullAsync(Guid orderId, CancellationToken ct) =>
        await _db.Orders
            .Include(o => o.Items)
            .Include(o => o.Obligations)
            .Include(o => o.Shipments)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");

    private static CartDto ToCartDto(Cart cart)
    {
        var items = cart.Items.Select(i => new CartItemDto(
            i.Id, i.VariantId, i.Variant.Sku, i.Variant.Product.NameVi, i.Variant.Product.NameEn,
            i.Quantity, i.Variant.PriceVnd, i.Variant.PriceVnd * i.Quantity, i.Variant.ComputeAvailability())).ToList();
        var mixed = items.Select(x => x.AvailabilityStatus).Distinct().Count() > 1;
        return new CartDto(cart.Id, items, items.Sum(x => x.LineSubtotalVnd), mixed);
    }

    private static PaymentObligationDto ToObligationDto(PaymentObligation o) =>
        new(o.Id, o.Type, o.Status, o.RevisionNumber, o.AmountVnd, o.PaidAmountVnd, o.IsEstimateOnly, o.PaymentReference, o.QrCodePayload, o.ExpiresAtUtc);

    private static ShipmentDto ToShipmentDto(Shipment s) =>
        new(s.Id, s.ShipmentGroupLabel, s.CarrierMode, s.CarrierName, s.TrackingCode, s.Status,
            s.AgreedCustomerFeeVnd, s.ActualCarrierFeeVnd, s.SellerVarianceVnd, s.CodExpectedVnd,
            s.CodStatus, s.CustomerConfirmedReceipt, s.DispatchedAtUtc, s.DeliveredAtUtc);

    private static OrderDetailDto ToOrderDto(Order o) =>
        new(o.Id, o.OrderNumber, o.CustomerId, o.Status, o.DeliveryMode, o.HasCustomItems, o.HasBackorderItems,
            o.RecipientName, o.RecipientPhone,
            $"{o.StreetLineSnapshot}, {o.WardNameSnapshot}, {o.ProvinceNameSnapshot}",
            o.SubtotalVnd, o.VoucherDiscountVnd, o.AppliedVoucherCode, o.AgreedShippingFeeVnd,
            o.TotalAmountVnd, o.PaidAmountVnd, o.RefundedAmountVnd,
            Math.Max(0, o.TotalAmountVnd - o.PaidAmountVnd),
            o.CreatedAtUtc,
            o.Items.Select(i => new OrderItemDto(i.Id, i.VariantId, i.CustomRequestId, i.SkuSnapshot, i.ProductNameSnapshot, i.IsBackorder, i.IsCustom, i.Quantity, i.UnitPriceVnd, i.AllocatedDiscountVnd, i.NetLineTotalVnd)).ToList(),
            o.Obligations.OrderBy(ob => ob.CreatedAtUtc).Select(ToObligationDto).ToList(),
            o.Shipments.OrderBy(s => s.CreatedAtUtc).Select(ToShipmentDto).ToList());

    private static AfterSalesCaseDto ToCaseDto(AfterSalesCase c) =>
        new(c.Id, c.OrderId, c.OpenedByUserId, c.Type, c.Status, c.Reason, c.InspectionPassed, c.StockRestored, c.ResolutionNotes, c.CreatedAtUtc);

    private static RefundRecordDto ToRefundDto(RefundRecord r) =>
        new(r.Id, r.OrderId, r.AfterSalesCaseId, r.IdempotencyKey, r.AmountVnd, r.Status, r.ExecutionMode, r.ExternalReference, r.CreatedAtUtc, r.ExecutedAtUtc);
}
