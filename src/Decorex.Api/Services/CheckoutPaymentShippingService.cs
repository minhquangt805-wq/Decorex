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
    private readonly IConfiguration _configuration;

    public CheckoutPaymentShippingService(
        AppDbContext db,
        IPaymentProvider paymentProvider,
        IShippingProvider shippingProvider,
        IHubContext<CommerceHub> hub, IConfiguration configuration)
    {
        _db = db;
        _paymentProvider = paymentProvider;
        _shippingProvider = shippingProvider;
        _hub = hub;
        _configuration = configuration;
    }

    // --- Cart ---
    // Same PostgreSQL commerce lock used by PlaceOrder: cart updates must not race selected-line checkout
    // or concurrent first-cart creation. A cart remains a non-reserving list while the store is paused.
    private async Task<Cart> LoadOrCreateCartAsync(string customerId, CancellationToken ct)
    {
        var cart = await _db.Carts.Include(c => c.Items).ThenInclude(i => i.Variant)
            .ThenInclude(v => v.Product).FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is not null) return cart;
        cart = new Cart { CustomerId = customerId };
        _db.Carts.Add(cart);
        await _db.SaveChangesAsync(ct);
        return cart;
    }

    public async Task<CartDto> GetCartAsync(string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var cart = await LoadOrCreateCartAsync(customerId, ct);
        var result = ToCartDto(cart);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<CartDto> AddCartItemAsync(string customerId, AddCartItemRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        CartRules.ValidateLineQuantity(req.Quantity);
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == req.VariantId && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Product variant not found.");

        if (!variant.Product.IsPublished || variant.Product.IsDiscontinued)
            throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "Draft, hidden, or discontinued products cannot be added to the cart.");
        if (variant.Product.Kind == ProductKind.CustomTemplate)
            throw new DomainException("CUSTOM_REQUIRES_QUOTE", "Custom design items must go through a Custom Design Request and Quote before checkout.");
        if (variant.ComputeAvailability() == ProductAvailabilityStatus.Unavailable)
            throw new DomainException("OUT_OF_STOCK", $"Variant {variant.Sku} is currently unavailable.");

        var cart = await LoadOrCreateCartAsync(customerId, ct);
        var existing = cart.Items.FirstOrDefault(i => i.VariantId == variant.Id);
        var quantity = CartRules.ValidateLineQuantity((long)(existing?.Quantity ?? 0) + req.Quantity);
        if (existing is null)
            _db.CartItems.Add(new CartItem { CartId = cart.Id, VariantId = variant.Id, Variant = variant, Quantity = quantity });
        else
            existing.Quantity = quantity;
        cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var result = ToCartDto(cart);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<CartDto> RemoveCartItemAsync(string customerId, Guid itemId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var cart = await LoadOrCreateCartAsync(customerId, ct);
        var item = cart.Items.FirstOrDefault(i => i.Id == itemId);
        if (item is not null)
        {
            cart.Items.Remove(item);
            _db.CartItems.Remove(item);
            cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        var result = ToCartDto(cart);
        await tx.CommitAsync(ct);
        return result;
    }

    // --- Checkout Preview, Best-Combo Voucher Suggestion & Place Order ---
    public async Task<CheckoutPreviewResponse> PreviewCheckoutAsync(string customerId, CheckoutPreviewRequest req, CancellationToken ct)
    {
        var settings = await EnsureStoreReadyForCheckoutAsync(ct);
        var address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        var (lines, _, customQuote, _) = await LoadCheckoutSourcesAsync(customerId, req.AcceptedCustomRequestId, req.SelectedCartItemIds, req.BuyNowItem, ct, req.AcceptedLargeQuantityRequestId, req.ExpectedLargeQuantityProposalVersion);

        var catalogSubtotal = lines.Sum(i => i.UnitPriceVnd * i.Quantity);
        var customSubtotal = customQuote?.ItemPriceVnd ?? 0;
        var subtotal = catalogSubtotal + customSubtotal;

        var totalWeight = lines.Sum(i => (i.Variant.PackingProfile?.WeightGrams ?? 400) * i.Quantity) + (customQuote is not null ? 500 : 0);
        var shippingQuote = await _shippingProvider.GetQuoteAsync(new ShippingQuoteRequest(
            settings.PickupProvinceCode!, settings.PickupWardCode!, address.ProvinceCode, address.WardCode,
            Math.Max(200, totalWeight), 0), ct);

        var shipmentGroups = req.DeliveryMode == DeliveryMode.Split && HasMixedFulfillment(lines, customQuote) ? 2 : 1;
        var (shippingFee, unconfirmedEstimate) = ShippingFeeComponents(shippingQuote.FeeVnd, shipmentGroups == 2, customQuote);

        var requestedCodes = CollectRequestedVoucherCodes(req.VoucherCode, req.VoucherCodes);
        if (lines.Any(l => l.BulkAgreement is not null) && requestedCodes.Count > 0)
            throw new DomainException("BULK_VOUCHER_NOT_AGREED", "A negotiated bulk price does not include additional voucher stacking.");
        var (appliedVouchers, goodsDiscountVnd, shippingDiscountVnd) = await ValidateVoucherSetAsync(
            customerId, requestedCodes, catalogSubtotal, customSubtotal, shippingFee, ct);

        var netShipping = Math.Max(0, shippingFee - shippingDiscountVnd);
        var total = subtotal - goodsDiscountVnd + netShipping;
        var (immediateOnline, codBalance) = ComputePaymentSplit(settings, lines, customQuote, goodsDiscountVnd, total, req.PreferCodForRemainingBalance);

        return new CheckoutPreviewResponse(
            subtotal, goodsDiscountVnd, netShipping + unconfirmedEstimate, total, immediateOnline, codBalance,
            HasEstimatedCustomShipping: customQuote is not null,
            shippingQuote.ProviderName, shippingQuote.IsSimulated, shippingQuote.ExpiresAtUtc,
            shippingDiscountVnd, appliedVouchers.Select(v => v.Code).ToList(), netShipping, unconfirmedEstimate);
    }

    public async Task<SuggestedVoucherComboDto> SuggestBestVouchersAsync(string customerId, CheckoutPreviewRequest req, CancellationToken ct)
    {
        var settings = await EnsureStoreReadyForCheckoutAsync(ct);
        var address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        var (lines, _, customQuote, _) = await LoadCheckoutSourcesAsync(customerId, req.AcceptedCustomRequestId, req.SelectedCartItemIds, req.BuyNowItem, ct, req.AcceptedLargeQuantityRequestId, req.ExpectedLargeQuantityProposalVersion);

        var catalogSubtotal = lines.Sum(i => i.UnitPriceVnd * i.Quantity);
        var customSubtotal = customQuote?.ItemPriceVnd ?? 0;
        var totalWeight = lines.Sum(i => (i.Variant.PackingProfile?.WeightGrams ?? 400) * i.Quantity) + (customQuote is not null ? 500 : 0);
        var shippingQuote = await _shippingProvider.GetQuoteAsync(new ShippingQuoteRequest(
            settings.PickupProvinceCode!, settings.PickupWardCode!, address.ProvinceCode, address.WardCode,
            Math.Max(200, totalWeight), 0), ct);
        var shipmentGroups = req.DeliveryMode == DeliveryMode.Split && HasMixedFulfillment(lines, customQuote) ? 2 : 1;
        var (shippingFee, _) = ShippingFeeComponents(shippingQuote.FeeVnd, shipmentGroups == 2, customQuote);

        if (lines.Any(l => l.BulkAgreement is not null)) return new SuggestedVoucherComboDto(Array.Empty<string>(), 0, 0, 0);
        var now = DateTimeOffset.UtcNow;
        var candidates = await _db.Vouchers
            .Where(v => v.IsActive && v.StartsAtUtc <= now && v.ExpiresAtUtc >= now && v.UsedCount < v.UsageLimit
                && (!v.IsPrivate || v.AssignedCustomerId == customerId))
            .ToListAsync(ct);

        var eligible = new List<Voucher>();
        foreach (var v in candidates)
        {
            if (await IsVoucherIndividuallyEligibleAsync(customerId, v, catalogSubtotal, customSubtotal, ct))
            {
                eligible.Add(v);
            }
        }

        // Partition by 3 groups (max 1 per group + null option) and evaluate all valid compatible combos
        var gProd = eligible.Where(v => v.Group == VoucherGroup.ProductPromotion).Cast<Voucher?>().Prepend(null).ToList();
        var gAcct = eligible.Where(v => v.Group == VoucherGroup.AccountBenefit).Cast<Voucher?>().Prepend(null).ToList();
        var gShip = eligible.Where(v => v.Group == VoucherGroup.Shipping).Cast<Voucher?>().Prepend(null).ToList();

        List<string> bestCodes = new();
        long bestProdDisc = 0, bestShipDisc = 0, bestTotal = 0;

        foreach (var vp in gProd)
        foreach (var va in gAcct)
        foreach (var vs in gShip)
        {
            var combo = new[] { vp, va, vs }.Where(x => x is not null).Select(x => x!).ToList();
            if (combo.Count == 0 || !AreVouchersMutuallyCompatible(combo)) continue;

            var (pDisc, sDisc) = ComputeVoucherSetDiscounts(combo, catalogSubtotal, customSubtotal, shippingFee);
            var totalSavings = pDisc + sDisc;
            if (totalSavings > bestTotal)
            {
                bestTotal = totalSavings;
                bestProdDisc = pDisc;
                bestShipDisc = sDisc;
                bestCodes = combo.Select(x => x.Code).ToList();
            }
        }

        return new SuggestedVoucherComboDto(bestCodes, bestProdDisc, bestShipDisc, bestTotal);
    }

    private static string CheckoutRequestFingerprint(PlaceOrderRequest req)
    {
        var json = JsonSerializer.Serialize(new { req.AddressId, req.DeliveryMode, req.PreferCodForRemainingBalance, req.AcceptedCustomRequestId,
            req.AcceptedLargeQuantityRequestId, req.ExpectedLargeQuantityProposalVersion, CartItemIds = req.SelectedCartItemIds?.Distinct().OrderBy(id => id).ToArray(),
            req.BuyNowItem, Codes = CollectRequestedVoucherCodes(req.VoucherCode, req.VoucherCodes).OrderBy(x => x, StringComparer.Ordinal).ToArray() });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
    }

    private static void VerifyCheckoutReplay(Order existing, string fingerprint)
    {
        if (existing.RequestFingerprint is not null && existing.RequestFingerprint != fingerprint)
            throw new DomainException("IDEMPOTENCY_KEY_CONFLICT", "Checkout idempotency key was already used for a different request.", StatusCodes.Status409Conflict);
    }

    public async Task<OrderDetailDto> PlaceOrderAsync(string customerId, PlaceOrderRequest req, CancellationToken ct)
    {
        var fingerprint = CheckoutRequestFingerprint(req);
        if (!string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            var existingOrder = await _db.Orders
                .Include(o => o.Items).Include(o => o.Obligations).Include(o => o.Shipments)
                .FirstOrDefaultAsync(o => o.CustomerId == customerId && o.IdempotencyKey == req.IdempotencyKey.Trim(), ct);
            if (existingOrder is not null)
            {
                VerifyCheckoutReplay(existingOrder, fingerprint);
                return ToOrderDto(existingOrder);
            }
        }

        var settings = await EnsureStoreReadyForCheckoutAsync(ct);
        var address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        var originalSettingsVersion = settings.SettingsVersion;
        var originalAddress = (address.ProvinceCode, address.WardCode, address.StreetLine);
        var province = await _db.LocalityProvinces.FindAsync(new object[] { address.ProvinceCode }, ct);
        var ward = await _db.LocalityWards.FindAsync(new object[] { address.WardCode }, ct);

        // Wave 3B / A-P1-3: Compute preliminary shipping quote OUTSIDE broad DB lock (no external network I/O inside pg_advisory_xact_lock!)
        var (preLines, _, preCustomQuote, _) = await LoadCheckoutSourcesAsync(
            customerId, req.AcceptedCustomRequestId, req.SelectedCartItemIds, req.BuyNowItem, ct, req.AcceptedLargeQuantityRequestId, req.ExpectedLargeQuantityProposalVersion);
        var preTotalWeight = preLines.Sum(i => (i.Variant.PackingProfile?.WeightGrams ?? 400) * i.Quantity) + (preCustomQuote is not null ? 500 : 0);
        var shippingQuote = await _shippingProvider.GetQuoteAsync(new ShippingQuoteRequest(
            settings.PickupProvinceCode!, settings.PickupWardCode!, address.ProvinceCode, address.WardCode,
            Math.Max(200, preTotalWeight), 0), ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // ADR-02 deterministic transaction-scoped PostgreSQL lock preventing concurrent stock/voucher overselling
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);

        // CRITICAL: Clear pre-lock ChangeTracker entities so EF Core reloads fresh committed stock/voucher/cart rows AFTER acquiring the lock!
        _db.ChangeTracker.Clear();
        if (!string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            var concurrentOrder = await _db.Orders.Include(o => o.Items).Include(o => o.Obligations).Include(o => o.Shipments)
                .FirstOrDefaultAsync(o => o.CustomerId == customerId && o.IdempotencyKey == req.IdempotencyKey.Trim(), ct);
            if (concurrentOrder is not null)
            {
                VerifyCheckoutReplay(concurrentOrder, fingerprint);
                await tx.CommitAsync(ct);
                return ToOrderDto(concurrentOrder);
            }
        }
        settings = await EnsureStoreReadyForCheckoutAsync(ct);
        address = await LoadValidatedCustomerAddressAsync(customerId, req.AddressId, ct);
        if (settings.SettingsVersion != originalSettingsVersion || originalAddress != (address.ProvinceCode, address.WardCode, address.StreetLine))
            throw new DomainException("CHECKOUT_INPUT_CHANGED", "Store or delivery details changed while retrieving shipping quote; retry checkout.", StatusCodes.Status409Conflict);

        // Snapshot active published legal PolicyVersions at checkout (A-P1-3 / PRB-07 / CORE-09)
        var publishedPolicies = await _db.PolicyDocuments
            .Include(d => d.Versions)
            .Where(d => d.PublishedVersionNumber > 0)
            .Select(d => new
            {
                d.Slug,
                RequiresReacceptance = d.Versions.Any(v => v.VersionNumber == d.PublishedVersionNumber && v.IsPublished && v.RequiresReacceptance),
                VersionNumber = d.PublishedVersionNumber,
                PolicyVersionId = d.Versions.Where(v => v.VersionNumber == d.PublishedVersionNumber && v.IsPublished).Select(v => (Guid?)v.Id).FirstOrDefault(),
                ContentHashSha256 = d.Versions.Where(v => v.VersionNumber == d.PublishedVersionNumber && v.IsPublished).Select(v => v.ContentHashSha256).FirstOrDefault()
            })
            .ToListAsync(ct);

        foreach (var policy in publishedPolicies.Where(p => p.RequiresReacceptance))
        {
            if (!policy.PolicyVersionId.HasValue || !await _db.PolicyAcceptanceRecords.AnyAsync(r => r.UserId == customerId && r.PolicyVersionId == policy.PolicyVersionId, ct))
                throw new DomainException("POLICY_ACCEPTANCE_REQUIRED", $"Review and accept the effective policy '{policy.Slug}' before placing a new order.", StatusCodes.Status409Conflict);
        }

        // Revalidate checkout sources, prices, stock, and capacity AFTER acquiring DB lock!
        var (lines, customRequest, customQuote, cartItemsToRemove) = await LoadCheckoutSourcesAsync(
            customerId, req.AcceptedCustomRequestId, req.SelectedCartItemIds, req.BuyNowItem, ct, req.AcceptedLargeQuantityRequestId, req.ExpectedLargeQuantityProposalVersion);

        var actualWeight = lines.Sum(line => (line.Variant.PackingProfile?.WeightGrams ?? 400) * line.Quantity) + (customQuote is not null ? 500 : 0);
        if (actualWeight != preTotalWeight || shippingQuote.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            throw new DomainException("CHECKOUT_QUOTE_STALE", "Shipping quote no longer matches the order, refresh checkout.", StatusCodes.Status409Conflict);
        var bulk = lines.SingleOrDefault(l => l.BulkAgreement is not null)?.BulkAgreement;
        var catalogSubtotal = lines.Sum(i => i.UnitPriceVnd * i.Quantity);
        var customSubtotal = customQuote?.ItemPriceVnd ?? 0;
        var subtotal = catalogSubtotal + customSubtotal;

        var isSplit = req.DeliveryMode == DeliveryMode.Split && HasMixedFulfillment(lines, customQuote);
        var (rawShippingFee, unconfirmedEstimate) = ShippingFeeComponents(shippingQuote.FeeVnd, isSplit, customQuote);

        var requestedCodes = CollectRequestedVoucherCodes(req.VoucherCode, req.VoucherCodes);
        if (lines.Any(l => l.BulkAgreement is not null) && requestedCodes.Count > 0)
            throw new DomainException("BULK_VOUCHER_NOT_AGREED", "A negotiated bulk price does not include additional voucher stacking.");
        var (appliedVouchers, goodsDiscountVnd, shippingDiscountVnd) = await ValidateVoucherSetAsync(
            customerId, requestedCodes, catalogSubtotal, customSubtotal, rawShippingFee, ct);

        var voucherAllocations = new Dictionary<Guid, long>();
        ComputeVoucherSetDiscounts(appliedVouchers, catalogSubtotal, customSubtotal, rawShippingFee, voucherAllocations);
        var voucherEntitlements = appliedVouchers.Select(v => new VoucherEntitlementSnapshot(
            v.Id, v.Code, VoucherTermsFingerprint(v), voucherAllocations[v.Id])).ToArray();
        var shippingFee = Math.Max(0, rawShippingFee - shippingDiscountVnd);
        var total = subtotal - goodsDiscountVnd + shippingFee;
        var (immediateOnline, codBalance) = ComputePaymentSplit(settings, lines, customQuote, goodsDiscountVnd, total, req.PreferCodForRemainingBalance);

        var holdMinutes = IdentityAndStoreService.FixedPaymentHoldMinutes;
        var orderNumber = $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var order = new Order
        {
            OrderNumber = orderNumber,
            CustomerId = customerId,
            RequestFingerprint = fingerprint,
            LargeQuantityRequestId = bulk?.Id, LargeQuantityProposalVersion = bulk?.ProposalVersion, AgreedBulkLeadTimeDays = bulk?.ProposedLeadTimeDays,
            Status = immediateOnline > 0 ? OrderStatus.PendingPayment : OrderStatus.Confirmed,
            DeliveryMode = isSplit ? DeliveryMode.Split : DeliveryMode.Combined,
            HasCustomItems = customQuote is not null,
            HasBackorderItems = lines.Any(i => i.Variant.AvailableQty < i.Quantity),
            RecipientName = address.RecipientName,
            RecipientPhone = address.PhoneNumber,
            ProvinceCode = address.ProvinceCode,
            ProvinceNameSnapshot = province?.NameVi ?? address.ProvinceCode,
            WardCode = address.WardCode,
            WardNameSnapshot = ward?.NameVi ?? address.WardCode,
            StreetLineSnapshot = address.StreetLine,
            SubtotalVnd = subtotal,
            VoucherDiscountVnd = goodsDiscountVnd,
            ShippingVoucherDiscountVnd = shippingDiscountVnd,
            AppliedVoucherCode = appliedVouchers.FirstOrDefault()?.Code,
            AppliedVoucherCodesJson = appliedVouchers.Count == 0 ? null : JsonSerializer.Serialize(appliedVouchers.Select(v => v.Code)),
            IdempotencyKey = string.IsNullOrWhiteSpace(req.IdempotencyKey) ? null : req.IdempotencyKey.Trim(),
            AgreedShippingFeeVnd = shippingFee,
            TotalAmountVnd = total,
            PolicySnapshotJson = JsonSerializer.Serialize(new
            {
                settings.CodEnabled,
                settings.CodAllowedForStocked,
                settings.CodAllowedForMadeToOrder,
                settings.CodAllowedForCustom,
                settings.MaxCodAmountVnd,
                settings.CatalogDepositMode,
                settings.DefaultCatalogDepositPercent,
                settings.DefaultCatalogDepositFixedVnd,
                settings.MadeToOrderDepositMode,
                settings.MadeToOrderDepositPercent,
                settings.MadeToOrderDepositFixedVnd,
                settings.CustomOrderDepositPercent,
                PaymentHoldMinutes = holdMinutes,
                settings.SettingsVersion,
                PublishedLegalPolicies = publishedPolicies,
                AppliedVoucherEntitlements = voucherEntitlements,
                CustomAgreement = customRequest is not null && customQuote is not null
                    ? new CustomAgreementSnapshot(customRequest.Id, customQuote.Id, customQuote.VersionNumber,
                        customQuote.ApprovedDesignRevisionId, customQuote.ItemPriceVnd, customQuote.DepositRequiredVnd)
                    : null
            })
        };

        // Build order items + atomic stock/backorder reservation (supports mixed stocked + backorder split on same SKU!)
        var rawLines = new List<(OrderItem Item, long RawLineTotal)>();
        var immediateCommit = immediateOnline == 0;
        var currentGlobalBackorders = await _db.ProductVariants.SumAsync(x => x.BackorderUsedQty, ct);
        var pendingGlobalBackorders = 0;
        foreach (var ci in lines.OrderBy(i => i.Variant.Id))
        {
            var v = ci.Variant;
            var available = v.AvailableQty;
            var stockedQty = Math.Min(available, ci.Quantity);
            var backorderQty = ci.Quantity - stockedQty;

            if (backorderQty > 0)
            {
                if (!v.AllowBackorder || (v.BackorderCapacityLimit - v.BackorderUsedQty) < backorderQty)
                {
                    throw new DomainException("INSUFFICIENT_CAPACITY", $"Insufficient stock or backorder capacity for SKU {v.Sku}.");
                }
                if (settings.GlobalBackorderCapacityLimit > 0 && currentGlobalBackorders + pendingGlobalBackorders + backorderQty > settings.GlobalBackorderCapacityLimit)
                {
                    throw new DomainException("GLOBAL_BACKORDER_CAPACITY_EXCEEDED",
                        $"Store global backorder capacity ({settings.GlobalBackorderCapacityLimit}) has been reached.");
                }
                pendingGlobalBackorders += backorderQty;
            }

            if (stockedQty > 0)
            {
                if (immediateCommit)
                {
                    // Confirmed immediately (e.g., pure COD): move directly to CommittedQty; OnHandQty deducted ONLY at dispatch!
                    v.CommittedQty += stockedQty;
                }
                else
                {
                    v.ReservedQty += stockedQty;
                }
                _db.StockReservations.Add(new StockReservation
                {
                    OrderId = order.Id,
                    VariantId = v.Id,
                    Quantity = stockedQty,
                    IsBackorderAllocation = false,
                    IsCommitted = immediateCommit,
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(holdMinutes)
                });
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    VariantId = v.Id,
                    MovementType = immediateCommit ? InventoryMovementType.Commit : InventoryMovementType.Reserve,
                    QuantityDelta = -stockedQty,
                    OnHandAfter = v.OnHandQty,
                    ReservedAfter = v.ReservedQty,
                    BackorderUsedAfter = v.BackorderUsedQty,
                    ReferenceType = "Order",
                    ReferenceId = order.OrderNumber,
                    Reason = immediateCommit ? "Immediate COD order stock commit (physical stock deducted on dispatch)" : "Checkout stocked reservation",
                    ActorUserId = customerId
                });
            }

            if (backorderQty > 0)
            {
                v.BackorderUsedQty += backorderQty;
                _db.StockReservations.Add(new StockReservation
                {
                    OrderId = order.Id,
                    VariantId = v.Id,
                    Quantity = backorderQty,
                    IsBackorderAllocation = true,
                    IsCommitted = immediateCommit,
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(holdMinutes)
                });
            }

            // Snapshot each fulfillment subline, even when the same SKU spans physical stock and made-to-order.
            foreach (var (quantity, backorder) in new[] { (stockedQty, false), (backorderQty, true) })
            {
                if (quantity == 0) continue;
                rawLines.Add((new OrderItem { OrderId = order.Id, VariantId = v.Id, SkuSnapshot = v.Sku,
                    ProductNameSnapshot = $"{v.Product.NameVi} - {v.NameVi}", IsBackorder = backorder,
                    IsCustom = false, Quantity = quantity, UnitPriceVnd = ci.UnitPriceVnd }, ci.UnitPriceVnd * quantity));
            }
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

        if (bulk is not null) bulk.ConvertedOrderId = order.Id;

        // Largest-remainder integer VND voucher allocation
        AllocateDiscountLargestRemainder(rawLines, goodsDiscountVnd);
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
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(holdMinutes)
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
                IsEstimateOnly = false,
                PaymentReference = $"COD{orderNumber.Replace("-", "")}"
            });
        }

        if (customQuote is not null)
        {
            order.Obligations.Add(new PaymentObligation { OrderId = order.Id, Type = ObligationType.PendingEstimateShipping,
                Status = ObligationStatus.AwaitingCustomerApproval, AmountVnd = unconfirmedEstimate, IsEstimateOnly = true,
                PaymentReference = $"EST-{orderNumber}", QrCodePayload = null });
        }

        // Shipments (Combined or Split)
        if (isSplit)
        {
            var feeEach = customQuote is null ? shippingFee / 2 : shippingFee;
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

        foreach (var voucher in appliedVouchers)
        {
            voucher.UsedCount += 1;
            _db.VoucherRedemptions.Add(new VoucherRedemption
            {
                VoucherId = voucher.Id,
                OrderId = order.Id,
                CustomerId = customerId,
                DiscountAppliedVnd = voucherAllocations[voucher.Id]
            });
        }

        _db.Orders.Add(order);
        if (order.HasCustomItems)
            await CustomCommitmentDeadline.StageAsync(_db, order, DateTimeOffset.UtcNow, ct);
        if (cartItemsToRemove.Count > 0)
        {
            _db.CartItems.RemoveRange(cartItemsToRemove);
        }

        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToOrderDto(order);
    }

    public async Task<PagedResult<OrderDetailDto>> ListOrdersAsync(string userId, string role, OrderStatus? status, int page, int pageSize, CancellationToken ct, string? orderNumber = null)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
        {
            throw new UnauthorizedAccessException("Private order lists are restricted to Seller or owning Customer (ADR-08).");
        }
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

        var needle = orderNumber?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(needle))
        {
            if (needle.Length > 100) throw new DomainException("INVALID_ORDER_SEARCH","Order number search is too long.");
            q = q.Where(o=>o.OrderNumber.ToUpper().Contains(needle));
        }
        var total = await q.CountAsync(ct);
        var list = await q.OrderByDescending(o => o.CreatedAtUtc).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
        return PaginationHelper.Create(list.Select(o => ToOrderDto(o, role == AppRoles.Seller)).ToList(), p, ps, total);
    }

    public async Task<OrderDetailDto> GetOrderAsync(Guid orderId, string userId, string role, CancellationToken ct)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
        {
            throw new UnauthorizedAccessException("Private order details are restricted to Seller or owning Customer (ADR-08).");
        }
        var order = await LoadOrderFullAsync(orderId, ct);
        if (role == AppRoles.Customer && order.CustomerId != userId)
        {
            throw new UnauthorizedAccessException("Cannot access another customer's order.");
        }
        return ToOrderDto(order, role == AppRoles.Seller);
    }

    public async Task<PaymentInstructionsDto> GetPaymentInstructionsAsync(Guid orderId, Guid obligationId, string customerId, CancellationToken ct)
    {
        var order = await _db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        var obligation = await _db.PaymentObligations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == obligationId && o.OrderId == orderId, ct)
            ?? throw new KeyNotFoundException("Payment obligation not found.");
        var remaining = obligation.AmountVnd - obligation.PaidAmountVnd;
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Completed || remaining <= 0 ||
            obligation.IsEstimateOnly || obligation.Type is ObligationType.CodBalance or ObligationType.PendingEstimateShipping ||
            obligation.Status is not (ObligationStatus.Pending or ObligationStatus.PartiallyPaid) ||
            obligation.ExpiresAtUtc <= DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(obligation.QrCodePayload))
            throw new DomainException("PAYMENT_NOT_PAYABLE", "This payment is settled, expired, not online, or not yet payable.", StatusCodes.Status409Conflict);
        var settings = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (settings is null || !settings.PaymentProviderVerified ||
            !string.Equals(settings.PaymentProviderMode, _paymentProvider.IsSimulated ? "LocalSimulation" : "SePay", StringComparison.OrdinalIgnoreCase) ||
            (!_paymentProvider.IsSimulated && !_configuration.GetValue<bool>("LiveProviders:SePayIntegrationVerified")))
            throw new PrerequisiteMissingException("Payment provider is not verified.", new[] { "VerifiedPaymentProvider" }, "/account/orders");

        var qr = await _paymentProvider.CreateQrIntentAsync(obligation.PaymentReference, remaining, ct);
        if (qr.AmountVnd != remaining || qr.PaymentReference != obligation.PaymentReference || qr.IsSimulated != _paymentProvider.IsSimulated)
            throw new ExternalProviderException(_paymentProvider.ProviderName, "Payment instructions do not match the remaining obligation.");
        if (!qr.IsSimulated)
        {
            static bool AuthorizedQr(string value, out Uri? uri)
            {
                return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps &&
                    (uri.Host == "qr.sepay.vn" || uri.Host == "vietqr.app") && uri.AbsolutePath == "/img" &&
                    string.IsNullOrEmpty(uri.UserInfo) && uri.IsDefaultPort;
            }
            if (!AuthorizedQr(obligation.QrCodePayload, out var original) || !AuthorizedQr(qr.QrCodePayload, out var fresh))
                throw new ExternalProviderException(_paymentProvider.ProviderName, "Unrecognized VietQR endpoint. Do not transfer.");
            var a = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(original!.Query);
            var b = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(fresh!.Query);
            if (!a.TryGetValue("acc", out var oldAcc) || !b.TryGetValue("acc", out var newAcc) || !oldAcc.Equals(newAcc) ||
                !a.TryGetValue("bank", out var oldBank) || !b.TryGetValue("bank", out var newBank) ||
                !string.Equals(oldBank.ToString(), newBank.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !b.TryGetValue("des", out var reference) || reference.ToString() != obligation.PaymentReference ||
                !b.TryGetValue("amount", out var amount) || !long.TryParse(amount.ToString(), out var parsed) || parsed != remaining)
                throw new DomainException("PAYMENT_DESTINATION_CHANGED", "The bank destination or amount changed. Contact the store for reconciliation; do not transfer.", StatusCodes.Status409Conflict);
        }
        return new PaymentInstructionsDto(orderId, obligationId, qr.ProviderName, qr.IsSimulated, qr.PaymentReference, remaining, qr.QrCodePayload, obligation.ExpiresAtUtc);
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

        if (string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase) && !_paymentProvider.VerifyRecipientAccount(payload.AccountNumber))
            throw new DomainException("WEBHOOK_RECIPIENT_NOT_VERIFIED", "Incoming transfer does not match the configured receiving account.", StatusCodes.Status403Forbidden);
        return await ProcessVerifiedTransferAsync(payload, ct);
    }

    // Internal trusted-provider entry; HTTP callers must pass webhook authentication first.
    internal async Task<WebhookProcessingResult> ProcessVerifiedTransferAsync(SePayWebhookPayload payload, CancellationToken ct)
    {
        if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase))
        {
            return new WebhookProcessingResult(true, false, "IgnoredOutboundTransfer", null, 0);
        }

        if (payload.TransferAmount <= 0)
        {
            throw new DomainException("INVALID_TRANSFER_AMOUNT", "Transfer amount must be greater than 0 VND.");
        }

        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // Acquire global stock/obligation lock FIRST so webhook never races with ReleaseExpiredReservationsAsync or PlaceOrderAsync (X16)!
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);

            // Recheck under the same stock/obligation lock; concurrent conflicting retries must not be acknowledged as duplicates.
            var existingEvent = await _db.WebhookEvents.AsNoTracking().SingleOrDefaultAsync(w =>
                w.ProviderName == _paymentProvider.ProviderName && w.ExternalEventId == payload.Id, ct);
            if (existingEvent is not null)
            {
                var original = JsonSerializer.Deserialize<SePayWebhookPayload>(existingEvent.PayloadJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                bool conflict = original is null || original.TransferAmount != payload.TransferAmount ||
                    !string.Equals(original.Content.Trim(), payload.Content.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(original.TransferType, payload.TransferType, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(original.AccountNumber) && !string.IsNullOrWhiteSpace(payload.AccountNumber) &&
                     !string.Equals(original.AccountNumber.Trim(), payload.AccountNumber.Trim(), StringComparison.OrdinalIgnoreCase));
                if (conflict)
                {
                    _db.AuditEvents.Add(new AuditEvent
                    {
                        ActorUserId = "system:sepay-webhook", ActorRole = "System", EntityType = "PaymentTransaction",
                        EntityId = payload.Id, Action = "ConflictingProviderTransaction",
                        DetailsJson = JsonSerializer.Serialize(new { ProviderName = _paymentProvider.ProviderName,
                            ExistingAmountVnd = original?.TransferAmount, IncomingAmountVnd = payload.TransferAmount })
                    });
                    await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N14", $"{existingEvent.Id}:conflict",
                        "WebhookEvent", existingEvent.Id.ToString(), "/seller/payments/unmatched", "Giao dịch cần đối soát",
                        "Conflicting payment requires reconciliation", CommerceNotifications.EmailMode.None, ct);
                    await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    throw new DomainException("CONFLICTING_TRANSACTION_PAYLOAD", "Provider transaction has conflicting economic identity; original preserved.", StatusCodes.Status409Conflict);
                }
                await tx.CommitAsync(ct);
                return new WebhookProcessingResult(true, true, "DuplicateIgnored", null, 0);
            }

            _db.WebhookEvents.Add(new WebhookEvent
            {
                ProviderName = _paymentProvider.ProviderName,
                ExternalEventId = payload.Id,
                PayloadJson = JsonSerializer.Serialize(payload),
                Processed = true
            });
            await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
            await _db.SaveChangesAsync(ct);

            // A reference is an exact token, not a substring (DEC... can be embedded in ADJDEC...).
            // Match active and expired obligations together so two distinct references never select an arbitrary row.
            var candidates = (await _db.PaymentObligations
                .Where(ob => !ob.IsEstimateOnly && ob.Type != ObligationType.CodBalance &&
                    (ob.Status == ObligationStatus.Pending || ob.Status == ObligationStatus.PartiallyPaid || ob.Status == ObligationStatus.Expired))
                .ToListAsync(ct))
                .Where(ob => ContainsExactPaymentReference(payload.Content, ob.PaymentReference))
                .Take(2).ToList();
            var unique = candidates.Count == 1 ? candidates[0] : null;
            var matched = unique is not null && unique.Status != ObligationStatus.Expired ? unique : null;

            if (matched is null)
            {
                // An ambiguous transfer is never auto-revived, even if one of its references is expired.
                var lateExpired = unique?.Status == ObligationStatus.Expired ? unique : null;

                if (lateExpired is not null)
                {
                    var lateOrder = await LoadOrderFullAsync(lateExpired.OrderId, ct);
                    var settings = await _db.StoreSettings.FirstAsync(ct);
                    var lateRemaining = Math.Max(0, lateExpired.AmountVnd - lateExpired.PaidAmountVnd);

                    var releasedReservations = await _db.StockReservations
                        .Where(r => r.OrderId == lateOrder.Id && r.IsReleased)
                        .ToListAsync(ct);

                    // Wave 3A / Spec §G / S-A03: O-S03 auto-revival requires:
                    // 1. Trustworthy normalized effective transfer timestamp strictly BEFORE hold expiry (< deadlineUtc, half-open)
                    // 2. EXACT full qualifying intent amount (== lateRemaining, NEVER partial or overpayment!)
                    // 3. Order is still Cancelled and ALL original stock, capacity, and voucher entitlements re-acquired atomically
                    var effectiveTransferUtc = _paymentProvider.NormalizeEffectiveTransferTimeUtc(payload.TransactionDate);
                    DateTimeOffset? holdDeadlineUtc = releasedReservations.Count > 0
                        ? releasedReservations.Min(r => r.ExpiresAtUtc)
                        : lateOrder.HasCustomItems && lateOrder.Items.All(i => i.IsCustom) ? lateExpired.ExpiresAtUtc : null;
                    var isTimelyTransfer = effectiveTransferUtc.HasValue &&
                        holdDeadlineUtc.HasValue &&
                        effectiveTransferUtc.Value >= lateExpired.CreatedAtUtc && effectiveTransferUtc.Value < holdDeadlineUtc.Value;

                    var canReacquire = isTimelyTransfer &&
                        lateRemaining > 0 &&
                        payload.TransferAmount == lateRemaining &&
                        lateOrder.Status == OrderStatus.Cancelled && !lateOrder.LargeQuantityRequestId.HasValue;

                    CustomDesignRequest? restoredCustom = null;
                    if (canReacquire && lateOrder.HasCustomItems)
                    {
                        // Expiry can release the converted request. Re-link only the exact original
                        // agreement, never a request the customer has already converted elsewhere.
                        CustomAgreementSnapshot? agreement = null;
                        try
                        {
                            using var snapshot = JsonDocument.Parse(lateOrder.PolicySnapshotJson ?? "{}");
                            if (snapshot.RootElement.TryGetProperty("CustomAgreement", out var savedAgreement))
                                agreement = savedAgreement.Deserialize<CustomAgreementSnapshot>();
                        }
                        catch (JsonException) { canReacquire = false; }
                        if (agreement is null) canReacquire = false;
                        else
                        {
                            var item = lateOrder.Items.SingleOrDefault(i => i.IsCustom && i.CustomRequestId == agreement.RequestId);
                            var request = await _db.CustomDesignRequests.Include(r => r.Quotes).Include(r => r.Revisions)
                                .SingleOrDefaultAsync(r => r.Id == agreement.RequestId && r.CustomerId == lateOrder.CustomerId, ct);
                            var quote = request?.Quotes.OrderByDescending(q => q.VersionNumber).FirstOrDefault();
                            var design = request?.Revisions.OrderByDescending(r => r.VersionNumber).FirstOrDefault();
                            if (item is null || request is null || request.ConvertedOrderId.HasValue ||
                                request.Status != CustomRequestStatus.QuoteAccepted || request.PausedForAmendment ||
                                quote is null || !quote.IsAcceptedByCustomer || !quote.AcceptedAtUtc.HasValue || quote.ChangesRequestedAtUtc.HasValue ||
                                quote.Id != agreement.QuoteId || quote.VersionNumber != agreement.QuoteVersion ||
                                quote.ItemPriceVnd != agreement.ItemPriceVnd || quote.DepositRequiredVnd != agreement.DepositRequiredVnd ||
                                design is null || !design.IsApprovedByCustomer || design.ChangesRequestedAtUtc.HasValue ||
                                design.Id != agreement.RevisionId || quote.ApprovedDesignRevisionId != agreement.RevisionId)
                                canReacquire = false;
                            else restoredCustom = request;
                        }
                    }

                    if (canReacquire)
                    {
                        var expectedStock = lateOrder.Items.Where(i => !i.IsCustom && i.VariantId.HasValue)
                            .GroupBy(i => (i.VariantId!.Value, i.IsBackorder)).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
                        var actualStock = releasedReservations.Where(r => !r.IsDispatched)
                            .GroupBy(r => (r.VariantId, r.IsBackorderAllocation)).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
                        if (releasedReservations.Any(r => r.IsDispatched) || expectedStock.Count != actualStock.Count ||
                            expectedStock.Any(x => actualStock.GetValueOrDefault(x.Key) != x.Value))
                            canReacquire = false;
                    }

                    var reacquirePlan = new List<(StockReservation Res, ProductVariant Variant)>();
                    var currentGlobalBackorders = await _db.ProductVariants.SumAsync(x => x.BackorderUsedQty, ct);
                    var pendingGlobalBackorders = 0;
                    var plannedStock = new Dictionary<Guid, int>();
                    var plannedBackorders = new Dictionary<Guid, int>();
                    if (canReacquire)
                    {
                        foreach (var r in releasedReservations)
                        {
                            var v = await _db.ProductVariants.Include(x => x.Product).SingleOrDefaultAsync(x => x.Id == r.VariantId, ct);
                            if (v is null || !v.IsActive || !v.Product.IsPublished || v.Product.IsDiscontinued || r.Quantity <= 0)
                            { canReacquire = false; break; }
                            if (r.IsBackorderAllocation)
                            {
                                if (!v.AllowBackorder || (v.BackorderCapacityLimit - v.BackorderUsedQty - plannedBackorders.GetValueOrDefault(v.Id)) < r.Quantity)
                                { canReacquire = false; break; }
                                if (settings.GlobalBackorderCapacityLimit > 0 && currentGlobalBackorders + pendingGlobalBackorders + r.Quantity > settings.GlobalBackorderCapacityLimit)
                                { canReacquire = false; break; }
                                pendingGlobalBackorders += r.Quantity;
                                plannedBackorders[v.Id] = plannedBackorders.GetValueOrDefault(v.Id) + r.Quantity;
                            }
                            else
                            {
                                if (v.AvailableQty - plannedStock.GetValueOrDefault(v.Id) < r.Quantity) { canReacquire = false; break; }
                                plannedStock[v.Id] = plannedStock.GetValueOrDefault(v.Id) + r.Quantity;
                            }
                            reacquirePlan.Add((r, v));
                        }
                    }

                    // A-P1-5 / X02: Re-validate & re-acquire original voucher entitlements atomically under the same lock!
                    var vouchersToReacquire = new List<(Voucher Voucher, long DiscountVnd)>();
                    if (canReacquire)
                    {
                        var appliedCodes = new List<string>();
                        List<VoucherEntitlementSnapshot>? terms = null;
                        try
                        {
                            if (!string.IsNullOrWhiteSpace(lateOrder.AppliedVoucherCodesJson))
                                appliedCodes = JsonSerializer.Deserialize<List<string>>(lateOrder.AppliedVoucherCodesJson) ?? [];
                            else if (!string.IsNullOrWhiteSpace(lateOrder.AppliedVoucherCode))
                                appliedCodes.Add(lateOrder.AppliedVoucherCode);
                            using var snapshot = JsonDocument.Parse(lateOrder.PolicySnapshotJson ?? "{}");
                            if (snapshot.RootElement.TryGetProperty("AppliedVoucherEntitlements", out var saved))
                                terms = saved.Deserialize<List<VoucherEntitlementSnapshot>>();
                        }
                        catch (JsonException) { canReacquire = false; }
                        // Older orders lack the exact original terms: preserve verified money for
                        // review rather than revive an expired voucher under a modified agreement.
                        if (appliedCodes.Count > 0 && (terms is null || terms.Count != appliedCodes.Count ||
                            terms.Select(t => t.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != terms.Count))
                            canReacquire = false;
                        var nowUtc = DateTimeOffset.UtcNow;
                        foreach (var code in appliedCodes.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            if (!canReacquire) break;
                            var saved = terms?.SingleOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));
                            var vch = saved is null ? null : await _db.Vouchers.FirstOrDefaultAsync(x => x.Id == saved.Id && x.Code == code, ct);
                            if (vch is null || saved is null || saved.DiscountVnd < 0 || !vch.IsActive ||
                                nowUtc < vch.StartsAtUtc || nowUtc > vch.ExpiresAtUtc ||
                                !string.Equals(saved.TermsFingerprint, VoucherTermsFingerprint(vch), StringComparison.Ordinal) ||
                                (vch.IsPrivate && !string.Equals(vch.AssignedCustomerId, lateOrder.CustomerId, StringComparison.Ordinal)))
                            { canReacquire = false; break; }
                            if (!string.IsNullOrWhiteSpace(vch.RequiredTierCode))
                            {
                                var (customerTier, requiredTier) = await ResolveTierEligibilityAsync(lateOrder.CustomerId, vch.RequiredTierCode, ct);
                                if (requiredTier is null || customerTier is null || customerTier.DisplayOrder < requiredTier.DisplayOrder)
                                { canReacquire = false; break; }
                            }
                            var alreadyRedeemedForOrder = await _db.VoucherRedemptions.AnyAsync(
                                vr => vr.VoucherId == vch.Id && vr.OrderId == lateOrder.Id, ct);
                            if (!alreadyRedeemedForOrder)
                            {
                                if (vch.UsedCount >= vch.UsageLimit)
                                { canReacquire = false; break; }
                                var custUses = await _db.VoucherRedemptions.CountAsync(
                                    vr => vr.VoucherId == vch.Id && vr.CustomerId == lateOrder.CustomerId, ct);
                                if (custUses >= vch.PerCustomerLimit)
                                { canReacquire = false; break; }
                                vouchersToReacquire.Add((vch, saved.DiscountVnd));
                            }
                        }
                    }

                    if (canReacquire)
                    {
                        foreach (var (vch, discountVnd) in vouchersToReacquire)
                        {
                            vch.UsedCount += 1;
                            _db.VoucherRedemptions.Add(new VoucherRedemption
                            {
                                VoucherId = vch.Id,
                                OrderId = lateOrder.Id,
                                CustomerId = lateOrder.CustomerId,
                                DiscountAppliedVnd = discountVnd
                            });
                        }

                        // Atomic re-acquisition succeeded! Commit stock & confirm order
                        foreach (var (r, v) in reacquirePlan)
                        {
                            r.IsReleased = false;
                            r.IsCommitted = true;
                            if (r.IsBackorderAllocation) v.BackorderUsedQty += r.Quantity;
                            else v.CommittedQty += r.Quantity;
                            _db.InventoryMovements.Add(new InventoryMovement
                            {
                                VariantId = v.Id,
                                MovementType = InventoryMovementType.Commit,
                                QuantityDelta = -r.Quantity,
                                OnHandAfter = v.OnHandQty,
                                ReservedAfter = v.ReservedQty,
                                BackorderUsedAfter = v.BackorderUsedQty,
                                ReferenceType = "Order",
                                ReferenceId = lateOrder.OrderNumber,
                                Reason = "O-S03 late payment atomic re-acquisition commit",
                                ActorUserId = "system:sepay-webhook"
                            });
                        }

                        var lateAlloc = Math.Min(payload.TransferAmount, lateRemaining);
                        var lateTx = new PaymentTransaction
                        {
                            OrderId = lateOrder.Id,
                            ProviderName = _paymentProvider.ProviderName,
                            ProviderTransactionId = payload.Id,
                            PaymentReference = lateExpired.PaymentReference,
                            AmountVnd = payload.TransferAmount,
                            Status = PaymentTransactionStatus.Verified,
                            IsSimulated = _paymentProvider.IsSimulated,
                            RawPayloadJson = JsonSerializer.Serialize(payload)
                        };
                        _db.PaymentTransactions.Add(lateTx);
                        _db.PaymentAllocations.Add(new PaymentAllocation
                        {
                            PaymentTransactionId = lateTx.Id,
                            PaymentObligationId = lateExpired.Id,
                            AllocatedAmountVnd = lateAlloc
                        });
                        lateExpired.PaidAmountVnd += lateAlloc;
                        lateExpired.Status = ObligationStatus.Paid;
                        lateOrder.PaidAmountVnd += lateAlloc; // Strictly allocated amount only!
                        lateOrder.Status = OrderStatus.Confirmed;
                        lateOrder.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        if (restoredCustom is not null)
                        {
                            restoredCustom.ConvertedOrderId = lateOrder.Id;
                            restoredCustom.Status = CustomRequestStatus.ConvertedToOrder;
                            restoredCustom.UpdatedAtUtc = lateOrder.UpdatedAtUtc;
                        }

                        var lateExcess = payload.TransferAmount - lateAlloc;
                        if (lateExcess > 0)
                        {
                            _db.PaymentTransactions.Add(new PaymentTransaction
                            {
                                OrderId = lateOrder.Id,
                                ProviderName = _paymentProvider.ProviderName,
                                ProviderTransactionId = $"derived:{lateTx.Id:N}",
                                ParentPaymentTransactionId = lateTx.Id,
                                PaymentReference = $"EXCESS:{lateExpired.PaymentReference}",
                                AmountVnd = lateExcess,
                                Status = PaymentTransactionStatus.Unmatched,
                                IsSimulated = _paymentProvider.IsSimulated,
                                RawPayloadJson = JsonSerializer.Serialize(new { OriginalTxId = payload.Id, ExcessVnd = lateExcess })
                            });
                        }

                        if (lateOrder.HasCustomItems)
                            await CustomCommitmentDeadline.StageAsync(_db, lateOrder, DateTimeOffset.UtcNow, ct);
                        await StagePaymentNoticeAsync(lateOrder, lateTx.Id.ToString(), "N12", "Thanh toán đã xác minh", "Payment verified", ct);
                        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                        await _db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        return new WebhookProcessingResult(true, false, "LatePaymentReacquiredAndConfirmed", lateOrder.Id, lateAlloc);
                    }

                    // Stock/capacity lost or partial late payment -> preserve full funds as Unmatched for Seller Action Center (never lose money or revive oversold order!)
                    _db.PaymentTransactions.Add(new PaymentTransaction
                    {
                        OrderId = lateOrder.Id,
                        ProviderName = _paymentProvider.ProviderName,
                        ProviderTransactionId = payload.Id,
                        PaymentReference = $"LATE_EXPIRED:{lateExpired.PaymentReference}",
                        AmountVnd = payload.TransferAmount,
                        Status = PaymentTransactionStatus.Unmatched,
                        IsSimulated = _paymentProvider.IsSimulated,
                        RawPayloadJson = JsonSerializer.Serialize(payload)
                    });
                    await StagePaymentNoticeAsync(lateOrder, $"{_paymentProvider.ProviderName}:{payload.Id}", "N13", "Thanh toán quá hạn cần đối soát", "Late payment requires reconciliation", ct);
                    await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    return new WebhookProcessingResult(true, false, "LatePaymentPreservedForActionCenter", lateOrder.Id, 0);
                }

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
                await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N14", $"{_paymentProvider.ProviderName}:{payload.Id}",
                    "PaymentTransaction", payload.Id, "/seller/payments/unmatched",
                    candidates.Count > 1 ? "Giao dịch có nhiều mã thanh toán, cần đối soát" : "Giao dịch chưa khớp",
                    candidates.Count > 1 ? "Ambiguous payment references require reconciliation" : "Unmatched payment received", CommerceNotifications.EmailMode.None, ct);
                await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new WebhookProcessingResult(true, false, "PreservedAsUnmatched", null, 0);
            }

            var order = await LoadOrderFullAsync(matched.OrderId, ct);
            if (matched.ExpiresAtUtc.HasValue && matched.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            {
                var effective = _paymentProvider.NormalizeEffectiveTransferTimeUtc(payload.TransactionDate);
                var exactTimely = effective.HasValue && effective >= matched.CreatedAtUtc && effective < matched.ExpiresAtUtc &&
                    payload.TransferAmount == matched.AmountVnd - matched.PaidAmountVnd;
                if (!exactTimely)
                {
                    var late = new PaymentTransaction { OrderId = order.Id, ProviderName = _paymentProvider.ProviderName,
                        ProviderTransactionId = payload.Id, PaymentReference = $"LATE_EXPIRED:{matched.PaymentReference}", AmountVnd = payload.TransferAmount,
                        Status = PaymentTransactionStatus.Unmatched, IsSimulated = _paymentProvider.IsSimulated, RawPayloadJson = JsonSerializer.Serialize(payload) };
                    _db.PaymentTransactions.Add(late);
                    await StagePaymentNoticeAsync(order, late.Id.ToString(), "N13", "Thanh toán quá hạn cần đối soát", "Late payment requires reconciliation", ct);
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    return new WebhookProcessingResult(true, false, "LatePaymentPreservedForActionCenter", order.Id, 0);
                }
            }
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
            var excess = payload.TransferAmount - alloc;

            _db.PaymentAllocations.Add(new PaymentAllocation
            {
                PaymentTransactionId = paymentTx.Id,
                PaymentObligationId = matched.Id,
                AllocatedAmountVnd = alloc
            });

            matched.PaidAmountVnd += alloc;
            matched.Status = matched.PaidAmountVnd >= matched.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;
            // Financial invariant: increment order.PaidAmountVnd ONLY by allocated amount (never corrupt with unallocated overpay!)
            order.PaidAmountVnd += alloc;

            if (excess > 0)
            {
                // Preserve unallocated overpayment for Seller Action Center reconciliation/refund
                _db.PaymentTransactions.Add(new PaymentTransaction
                {
                    OrderId = order.Id,
                    ProviderName = _paymentProvider.ProviderName,
                    ProviderTransactionId = $"derived:{paymentTx.Id:N}",
                    ParentPaymentTransactionId = paymentTx.Id,
                    PaymentReference = $"EXCESS:{matched.PaymentReference}",
                    AmountVnd = excess,
                    Status = PaymentTransactionStatus.Unmatched,
                    IsSimulated = _paymentProvider.IsSimulated,
                    RawPayloadJson = JsonSerializer.Serialize(new { OriginalTxId = payload.Id, ExcessVnd = excess })
                });
            }

            if (order.Status == OrderStatus.PendingPayment && matched.Status == ObligationStatus.Paid &&
                order.Obligations.Where(o => !o.IsEstimateOnly && (o.Type is ObligationType.FixedDeposit or ObligationType.MadeToOrderDeposit or ObligationType.FixedBalance)).All(o => o.Status == ObligationStatus.Paid))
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
                            // Canonical invariant: Confirmation moves Hold -> Committed Unshipped; physical OnHandQty is deducted ONLY on dispatch!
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
                                Reason = "Payment verified: hold promoted to committed unshipped",
                                ActorUserId = "system:sepay-webhook"
                            });
                        }
                    }
                }
            }
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;

            if (order.HasCustomItems)
                await CustomCommitmentDeadline.StageAsync(_db, order, DateTimeOffset.UtcNow, ct);
            await StagePaymentNoticeAsync(order, paymentTx.Id.ToString(), "N12", "Thanh toán đã xác minh", "Payment verified", ct);
            if (matched.Status == ObligationStatus.PartiallyPaid || excess > 0)
                await StagePaymentNoticeAsync(order, paymentTx.Id.ToString(), "N13", "Thanh toán cần đối soát", "Payment requires reconciliation", ct);
            await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await _hub.Clients.Group($"user:{order.CustomerId}").SendAsync("OrderStatusChanged", new { order.Id, order.OrderNumber, order.Status }, ct);
            return new WebhookProcessingResult(true, false, matched.Status.ToString(), order.Id, alloc);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException pgEx && pgEx.SqlState == "23505" && pgEx.ConstraintName == "IX_WebhookEvents_ProviderName_ExternalEventId")
        {
            return new WebhookProcessingResult(true, DuplicateIgnored: true, "DuplicateIgnored", null, 0);
        }
    }

    private static bool ContainsExactPaymentReference(string content, string reference)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(reference)) return false;
        var start = 0;
        while (start < content.Length)
        {
            var index = content.IndexOf(reference, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            var end = index + reference.Length;
            if ((index == 0 || !char.IsLetterOrDigit(content[index - 1])) &&
                (end == content.Length || !char.IsLetterOrDigit(content[end]))) return true;
            start = index + 1;
        }
        return false;
    }

    // --- Q04 Custom Shipping Adjustment (Requires Customer Approval) ---
    private async Task StagePaymentNoticeAsync(Order order, string eventId, string family, string vi, string en, CancellationToken ct)
    {
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, family, eventId,
            "Order", order.Id.ToString(), $"/account/orders/{order.Id}", vi, en,
            family == "N12" ? CommerceNotifications.EmailMode.Essential : CommerceNotifications.EmailMode.None, ct);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, family, eventId,
            "Order", order.Id.ToString(), $"/seller/orders/{order.Id}", vi, en, CommerceNotifications.EmailMode.None, ct);
    }

    public async Task<PaymentObligationDto> ProposeCustomShippingAdjustmentAsync(Guid orderId, string sellerId, ProposeCustomShippingAdjustmentRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(orderId, ct);
        var order = await LoadOrderFullAsync(orderId, ct);
        if (!order.HasCustomItems)
        {
            throw new DomainException("Q08_ORDINARY_SHIPPING_FIXED", "Ordinary catalog order shipping cannot be increased after checkout (Q08: Seller bears variance).");
        }

        var target = RequireAdjustableCustomParcel(order);
        var estimate = order.Obligations.SingleOrDefault(o => o.Type == ObligationType.PendingEstimateShipping && o.Status == ObligationStatus.AwaitingCustomerApproval);
        if (order.Obligations.Any(o => o.Type == ObligationType.ShippingAdjustment && o.Status == ObligationStatus.AwaitingCustomerApproval))
            throw new DomainException("SHIPPING_PROPOSAL_PENDING", "Resolve the existing shipping proposal before changing the fee.", StatusCodes.Status409Conflict);
        if (req.NewShippingFeeVnd < order.AgreedShippingFeeVnd - target.AgreedCustomerFeeVnd)
            throw new DomainException("ALREADY_FIXED_SHIPPING_FEE", "Cannot reduce confirmed shipping of another parcel.", StatusCodes.Status409Conflict);
        var delta = req.NewShippingFeeVnd - order.AgreedShippingFeeVnd;
        // Estimate is not payable. At or below the agreed estimate ceiling, finalize actual cost;
        // above it requires new consent before any QR or total change.
        if (estimate is not null && delta >= 0 && delta <= estimate.AmountVnd)
        {
            estimate.Status = ObligationStatus.Cancelled;
            var finalized = new PaymentObligation { OrderId = order.Id, Type = ObligationType.ShippingAdjustment,
                Status = delta == 0 ? ObligationStatus.Paid : ObligationStatus.Pending, RevisionNumber = order.Obligations.Count + 1,
                AmountVnd = delta, PaymentReference = $"ADJ{order.OrderNumber.Replace("-", "")}R{order.Obligations.Count + 1}" };
            if (delta > 0) finalized.QrCodePayload = (await _paymentProvider.CreateQrIntentAsync(finalized.PaymentReference, delta, ct)).QrCodePayload;
            order.AgreedShippingFeeVnd += delta; order.TotalAmountVnd += delta; target.AgreedCustomerFeeVnd += delta;
            _db.PaymentObligations.Add(finalized);
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N22", finalized.Id.ToString(), "ShippingAdjustment", finalized.Id.ToString(), $"/account/orders/{order.Id}", "Đã chốt phí giao hàng", "Shipping fee finalized", CommerceNotifications.EmailMode.Optional, ct);
            await _db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return ToObligationDto(finalized);
        }
        if (delta == 0)
        {
            throw new DomainException("INVALID_ADJUSTMENT", "New shipping fee equals the current agreed shipping fee.");
        }

        // P0 #3: Legitimate custom shipping DECREASE -> reduce agreed fee & unpaid obligations or create pending RefundRecord!
        if (delta < 0)
        {
            var absDelta = Math.Abs(delta);
            order.AgreedShippingFeeVnd = Math.Max(0, order.AgreedShippingFeeVnd - absDelta);
            order.TotalAmountVnd = Math.Max(0, order.TotalAmountVnd - absDelta);
            target.AgreedCustomerFeeVnd -= absDelta;
            if (estimate is not null) estimate.Status = ObligationStatus.Cancelled;
            long rem = absDelta;
            foreach (var unpaidOb in order.Obligations
                .Where(o => !o.IsEstimateOnly && (o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid))
                .OrderByDescending(o => o.CreatedAtUtc))
            {
                if (rem <= 0) break;
                var unpaid = Math.Max(0, unpaidOb.AmountVnd - unpaidOb.PaidAmountVnd);
                var red = Math.Min(unpaid, rem);
                if (red > 0)
                {
                    unpaidOb.AmountVnd -= red;
                    if (unpaidOb.PaidAmountVnd >= unpaidOb.AmountVnd) unpaidOb.Status = ObligationStatus.Paid;
                    if (unpaidOb.Type == ObligationType.CodBalance) { var codParcel = order.Shipments.FirstOrDefault(x => x.CodExpectedVnd > 0 && x.Status == ShipmentStatus.PendingDispatch); if (codParcel is not null) codParcel.CodExpectedVnd = Math.Max(0, codParcel.CodExpectedVnd - red); }
                    rem -= red;
                }
            }
            if (rem > 0 && order.PaidAmountVnd > order.RefundedAmountVnd)
            {
                _db.RefundRecords.Add(new RefundRecord
                {
                    OrderId = order.Id,
                    IdempotencyKey = $"custom-ship-dec:{order.Id:N}:{order.Obligations.Count + 1}",
                    AmountVnd = Math.Min(rem, order.PaidAmountVnd - order.RefundedAmountVnd),
                    Status = RefundStatus.PendingApproval,
                    ExecutionMode = "Manual"
                });
            }

            var creditOb = new PaymentObligation
            {
                OrderId = order.Id,
                Type = ObligationType.ShippingAdjustment,
                Status = ObligationStatus.Paid,
                RevisionNumber = order.Obligations.Count + 1,
                AmountVnd = 0,
                PaidAmountVnd = 0,
                IsEstimateOnly = false,
                PaymentReference = $"ADJDEC{order.OrderNumber.Replace("-", "")}R{order.Obligations.Count + 1}"
            };
            _db.PaymentObligations.Add(creditOb);
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N22", creditOb.Id.ToString(),
                "ShippingAdjustment", creditOb.Id.ToString(), $"/account/orders/{order.Id}", "Phí giao hàng đã giảm", "Shipping fee reduced", CommerceNotifications.EmailMode.Optional, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ToObligationDto(creditOb);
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
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N22", ob.Id.ToString(),
            "ShippingAdjustment", ob.Id.ToString(), $"/account/orders/{order.Id}", "Đề xuất điều chỉnh phí giao hàng", "Shipping fee adjustment proposed", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToObligationDto(ob);
    }

    public async Task<PaymentObligationDto> ApproveCustomShippingAdjustmentAsync(Guid orderId, Guid obligationId, string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(orderId, ct);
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

        var target = RequireAdjustableCustomParcel(order);
        var estimate = order.Obligations.SingleOrDefault(o => o.Type == ObligationType.PendingEstimateShipping && o.Status == ObligationStatus.AwaitingCustomerApproval);
        if (estimate is not null) estimate.Status = ObligationStatus.Cancelled;
        var qr = await _paymentProvider.CreateQrIntentAsync(ob.PaymentReference, ob.AmountVnd, ct);
        ob.Status = ObligationStatus.Pending;
        ob.QrCodePayload = qr.QrCodePayload;
        order.AgreedShippingFeeVnd += ob.AmountVnd;
        target.AgreedCustomerFeeVnd += ob.AmountVnd;
        order.TotalAmountVnd += ob.AmountVnd;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N22", $"{ob.Id}:approved",
            "ShippingAdjustment", ob.Id.ToString(), $"/seller/orders/{order.Id}", "Khách hàng đã duyệt phí giao hàng", "Customer approved shipping adjustment", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToObligationDto(ob);
    }

    private static Shipment RequireAdjustableCustomParcel(Order order)
    {
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Completed) throw new DomainException("INVALID_ORDER_STATE", "Closed order shipping cannot change.", StatusCodes.Status409Conflict);
        var target = order.Shipments.SingleOrDefault(s => !s.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase));
        if (target is null || target.Status != ShipmentStatus.PendingDispatch || target.DispatchIntentState != DispatchIntentState.None)
            throw new DomainException("SHIPPING_ALREADY_DISPATCHED", "Cannot change agreed fee after carrier handoff or while a dispatch is uncertain.", StatusCodes.Status409Conflict);
        return target;
    }

    // --- Shipping Dispatch (GHN / Manual), Durable Parcel Intent, Reconcile, Q08 Variance, Delivery & COD ---
    public async Task<ShipmentDto> DispatchShipmentAsync(Guid shipmentId, string sellerId, DispatchShipmentRequest req, CancellationToken ct)
    {
        if (_shippingProvider is DisabledShippingAdapter) throw DisabledShippingAdapter.Missing();
        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        string? parcelRef = null;
        ShippingQuoteRequest? ghnQuoteReq = null;

        // PHASE 1 (Short locked DB transaction): validate guards & persist durable parcel-level dispatch intent BEFORE external side effect!
        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
            await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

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
            if (shipment.Status != ShipmentStatus.PendingDispatch || shipment.DispatchIntentState == DispatchIntentState.Confirmed)
            {
                throw new DomainException("SHIPMENT_ALREADY_DISPATCHED", "Shipment has already been handed off.");
            }
            if (shipment.DispatchIntentState is DispatchIntentState.PendingExternal or DispatchIntentState.UnknownExternal)
            {
                throw new DomainException("DISPATCH_PENDING_RECONCILE",
                    "Dispatch is already pending or has an unknown external carrier result. Reconcile via POST /shipments/{id}/reconcile-dispatch before retrying.",
                    StatusCodes.Status409Conflict);
            }

            // B05 / CORE-08: Custom items require customer-approved FinishedProductProof before dispatch!
            if (order.HasCustomItems)
            {
                var isWave1StockedOnly = order.DeliveryMode == DeliveryMode.Split &&
                    shipment.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase);
                if (!isWave1StockedOnly)
                {
                    if (order.Obligations.Any(o => o.Type == ObligationType.PendingEstimateShipping && o.Status == ObligationStatus.AwaitingCustomerApproval))
                        throw new DomainException("CUSTOM_SHIPPING_NOT_FINALIZED", "Finalize custom shipping estimate before dispatch.", StatusCodes.Status409Conflict);
                    var customReqIds = order.Items.Where(i => i.CustomRequestId.HasValue).Select(i => i.CustomRequestId!.Value).Distinct().ToList();
                    if (await _db.CustomDesignRequests.AnyAsync(r => customReqIds.Contains(r.Id) && r.PausedForAmendment, ct))
                        throw new DomainException("CUSTOM_AMENDMENT_PENDING", "A pending custom amendment must be accepted or rejected before dispatch.", StatusCodes.Status409Conflict);
                    var approvedCount = await _db.CustomDesignRequests.CountAsync(
                        r => customReqIds.Contains(r.Id) && r.ConvertedOrderId == order.Id &&
                            r.CustomerId == order.CustomerId && r.Status == CustomRequestStatus.ProofApproved, ct);
                    if (customReqIds.Count == 0 || approvedCount != customReqIds.Count)
                        throw new DomainException("CUSTOM_PROOF_APPROVAL_REQUIRED",
                            "Custom order cannot be dispatched until the customer approves the finished product proof (B05).",
                            StatusCodes.Status409Conflict);
                }
            }

            if (await _db.AfterSalesCases.AnyAsync(c => c.OrderId == order.Id &&
                (c.Type == AfterSalesType.Cancellation || c.Type == AfterSalesType.DeliveryDispute || c.Type == AfterSalesType.DeadlineDelay) &&
                (c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview || c.Status == AfterSalesStatus.InspectionPending), ct))
                throw new DomainException("BLOCKING_AFTER_SALES_CASE", "Resolve the open cancellation, delay or delivery dispute before dispatch.", StatusCodes.Status409Conflict);
            var onlineUnpaid = order.Obligations.Any(o => !o.IsEstimateOnly && o.Type != ObligationType.CodBalance && o.AmountVnd > o.PaidAmountVnd &&
                o.Status is not (ObligationStatus.Cancelled or ObligationStatus.Paid));
            var remainingCod = order.Obligations.Where(o => o.Type == ObligationType.CodBalance && o.Status is not (ObligationStatus.Cancelled or ObligationStatus.Expired))
                .Sum(o => Math.Max(0, o.AmountVnd - o.PaidAmountVnd));
            if (onlineUnpaid || Math.Max(0, order.TotalAmountVnd - order.PaidAmountVnd) > remainingCod)
                throw new DomainException("ONLINE_BALANCE_UNPAID", "All required online amounts must be verified before dispatch; only the agreed COD balance may remain.", StatusCodes.Status409Conflict);

            var shipmentReservations = await LoadShipmentCommittedReservationsAsync(order, shipment, ct);
            var shipmentHasCatalogItems = ShipmentHasCatalogItems(order, shipment);
            if (shipmentHasCatalogItems && shipmentReservations.Count == 0)
            {
                throw new DomainException("MISSING_STOCK_ALLOCATION",
                    "Cannot dispatch shipment because committed stock allocations are missing or were released.",
                    StatusCodes.Status409Conflict);
            }

            if (req.CarrierMode == CarrierMode.ManualAlternate && !settings.ManualAlternateCarrierEnabled)
            {
                throw new PrerequisiteMissingException(
                    "Manual alternate carrier is disabled in store settings (O04).",
                    new[] { "ManualAlternateCarrierEnabled" },
                    "/seller/settings");
            }

            // Assign stable unique per-parcel reference (NEVER share order.OrderNumber across split parcels!)
            if (string.IsNullOrWhiteSpace(shipment.ClientParcelReference))
            {
                shipment.ClientParcelReference = $"{order.OrderNumber}-P{shipment.Id.ToString("N")[..8].ToUpperInvariant()}";
            }
            parcelRef = shipment.ClientParcelReference;

            if (req.CarrierMode == CarrierMode.ManualAlternate)
            {
                if (string.IsNullOrWhiteSpace(req.ManualTrackingCode))
                {
                    throw new DomainException("TRACKING_REQUIRED", "Manual tracking code is required.");
                }
                if (!shipment.ManualQuoteProposedAtUtc.HasValue || !shipment.ManualQuoteCustomerApproved)
                {
                    throw new DomainException("MANUAL_QUOTE_NOT_APPROVED", "Cannot dispatch via manual carrier while customer consent is pending.", StatusCodes.Status409Conflict);
                }
                if (!string.IsNullOrWhiteSpace(req.ManualCarrierName) && !string.Equals(req.ManualCarrierName.Trim(), shipment.ManualQuoteCarrierName, StringComparison.OrdinalIgnoreCase))
                    throw new DomainException("MANUAL_QUOTE_CARRIER_MISMATCH", "The carrier must match the customer-approved proposal.", StatusCodes.Status409Conflict);
                var resolvedFee = req.ActualCarrierFeeVnd ?? shipment.ManualQuoteFeeVnd ?? shipment.AgreedCustomerFeeVnd;
                if (resolvedFee <= 0)
                {
                    throw new DomainException("INVALID_SHIPPING_FEE", "Manual carrier dispatch requires a positive carrier fee (no fake zero fee).");
                }

                shipment.CarrierMode = CarrierMode.ManualAlternate;
                shipment.CarrierName = string.IsNullOrWhiteSpace(req.ManualCarrierName) ? (shipment.ManualQuoteCarrierName ?? "ManualCarrier") : req.ManualCarrierName.Trim();
                shipment.TrackingCode = req.ManualTrackingCode.Trim();
                shipment.ActualCarrierFeeVnd = resolvedFee;
                shipment.DispatchIntentState = DispatchIntentState.Confirmed;
                shipment.DispatchAttemptCount += 1;
                shipment.DispatchInitiatedAtUtc = DateTimeOffset.UtcNow;

                await ApplyDispatchedStateAndDeductStockAsync(order, shipment, shipmentReservations, sellerId, ct);
                await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return ToShipmentDto(shipment);
            }

            // GHN path: use only the lines assigned to this shipment, including the custom second wave.
            var isStockedWave = shipment.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase);
            var parcelLines = order.Items.Where(i => order.DeliveryMode != DeliveryMode.Split ||
                (isStockedWave ? !i.IsBackorder && !i.IsCustom : i.IsBackorder || i.IsCustom)).ToList();
            if (parcelLines.Count == 0)
                throw new DomainException("EMPTY_SHIPMENT", "The selected shipment has no assigned order items.");
            var variantIds = parcelLines.Where(i => i.VariantId.HasValue).Select(i => i.VariantId!.Value).Distinct().ToList();
            var profiles = await _db.ProductVariants.Include(v => v.PackingProfile)
                .Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.PackingProfile, ct);
            var parcelItems = parcelLines.Select(i =>
            {
                var profile = i.VariantId.HasValue ? profiles.GetValueOrDefault(i.VariantId.Value) : null;
                return new ShippingParcelItem(i.ProductNameSnapshot, i.SkuSnapshot, i.Quantity, i.UnitPriceVnd,
                    profile?.WeightGrams ?? (i.IsCustom ? 500 : 400), profile?.LengthCm ?? 25,
                    profile?.WidthCm ?? 20, profile?.HeightCm ?? 15);
            }).ToList();
            // The packing-profile dimensions are per unit. Stack heights conservatively;
            // actual custom/oversized measurements remain a carrier staging gate.
            var actualWeightGrams = checked(parcelItems.Sum(i => i.WeightGrams * i.Quantity));
            var parcel = new ShippingParcelDetails(
                shipment.OverrideRecipientName ?? order.RecipientName,
                shipment.OverrideRecipientPhone ?? order.RecipientPhone,
                shipment.OverrideStreetLine ?? order.StreetLineSnapshot,
                parcelItems.Max(i => i.LengthCm), parcelItems.Max(i => i.WidthCm),
                checked(parcelItems.Sum(i => i.HeightCm * i.Quantity)), parcelItems);
            var destProvince = shipment.OverrideProvinceCode ?? order.ProvinceCode;
            var destWard = shipment.OverrideWardCode ?? order.WardCode;

            ghnQuoteReq = new ShippingQuoteRequest(
                settings.PickupProvinceCode!, settings.PickupWardCode!, destProvince, destWard,
                Math.Max(200, actualWeightGrams), shipment.CodExpectedVnd, parcel);

            shipment.CarrierMode = CarrierMode.Ghn;
            shipment.DispatchIntentState = DispatchIntentState.PendingExternal;
            shipment.DispatchAttemptCount += 1;
            shipment.DispatchInitiatedAtUtc = DateTimeOffset.UtcNow;
            shipment.LastExternalError = null;

            await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        // PHASE 2 (OUTSIDE DB lock): call external carrier using unique per-parcel ClientParcelReference
        DispatchShipmentResult dispatchResult;
        try
        {
            dispatchResult = await _shippingProvider.CreateShipmentAsync(parcelRef!, ghnQuoteReq!, ct);
        }
        catch (Exception ex)
        {
            // Uncertain external effect: mark UnknownExternal (stock stays committed, duplicate dispatch blocked, reconcile required!)
            var failedShipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct);
            if (failedShipment is not null && failedShipment.DispatchIntentState == DispatchIntentState.PendingExternal)
            {
                failedShipment.DispatchIntentState = DispatchIntentState.UnknownExternal;
                failedShipment.LastExternalError = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message;
                _db.AuditEvents.Add(new AuditEvent
                {
                    ActorUserId = sellerId,
                    ActorRole = AppRoles.Seller,
                    EntityType = "Shipment",
                    EntityId = shipmentId.ToString(),
                    Action = "DispatchExternalOutcomeUnknown",
                    DetailsJson = JsonSerializer.Serialize(new { ParcelReference = parcelRef, ErrorType = ex.GetType().Name })
                });
                await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
                await _db.SaveChangesAsync(ct);
            }
            if (ex is ExternalProviderException) throw;
            throw new ExternalProviderException(_shippingProvider.ProviderName, "Carrier dispatch outcome unknown; reconcile before retrying.");
        }

        // PHASE 3 (Short locked DB transaction): finalize confirmed dispatch & deduct physical stock ONCE
        return await FinalizeConfirmedGhnDispatchLockedAsync(shipmentId, sellerId, dispatchResult, req.ActualCarrierFeeVnd, ct);
    }

    public async Task<ShipmentDto> ReconcileUnknownShipmentDispatchAsync(Guid shipmentId, string sellerId, CancellationToken ct)
    {
        if (_shippingProvider is DisabledShippingAdapter) throw DisabledShippingAdapter.Missing();
        var snapshot = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        if (snapshot.Status is ShipmentStatus.Dispatched or ShipmentStatus.Delivered)
        {
            var existing = await _db.Shipments.Include(s => s.Events).FirstAsync(s => s.Id == shipmentId, ct);
            return ToShipmentDto(existing);
        }

        if (snapshot.DispatchIntentState is not (DispatchIntentState.PendingExternal or DispatchIntentState.UnknownExternal) ||
            string.IsNullOrWhiteSpace(snapshot.ClientParcelReference))
        {
            throw new DomainException("NO_PENDING_DISPATCH_TO_RECONCILE",
                "Shipment does not have a pending or unknown external dispatch intent to reconcile.",
                StatusCodes.Status409Conflict);
        }

        // Query external carrier OUTSIDE DB lock using stable unique per-parcel reference
        var externalFound = await _shippingProvider.LookupShipmentByReferenceAsync(snapshot.ClientParcelReference, ct);
        if (externalFound is not null)
        {
            return await FinalizeConfirmedGhnDispatchLockedAsync(shipmentId, sellerId, externalFound, actualCarrierFeeOverride: null, ct);
        }

        // Carrier confirmed parcel was NOT created -> reset intent safely to None so Seller may retry
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(snapshot.OrderId, ct);
        var shipment = await _db.Shipments.Include(s => s.Events).FirstAsync(s => s.Id == shipmentId, ct);
        if (shipment.Status is not (ShipmentStatus.Dispatched or ShipmentStatus.Delivered))
        {
            shipment.DispatchIntentState = DispatchIntentState.None;
            shipment.LastExternalError = "Carrier lookup confirmed parcel absent; safe to retry dispatch.";
            _db.AuditEvents.Add(new AuditEvent
            {
                ActorUserId = sellerId,
                ActorRole = AppRoles.Seller,
                EntityType = "Shipment",
                EntityId = shipmentId.ToString(),
                Action = "ReconcileDispatchConfirmedAbsent",
                DetailsJson = JsonSerializer.Serialize(new { shipment.ClientParcelReference })
            });
            await _db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    internal async Task<bool> TryReconcileObservedDispatchAsync(Guid shipmentId, CancellationToken ct)
    {
        var shipment = await _db.Shipments.AsNoTracking().SingleAsync(s => s.Id == shipmentId, ct);
        if (shipment.DispatchIntentState is not (DispatchIntentState.PendingExternal or DispatchIntentState.UnknownExternal) ||
            string.IsNullOrWhiteSpace(shipment.ClientParcelReference)) return false;
        var observed = await _shippingProvider.LookupShipmentByReferenceAsync(shipment.ClientParcelReference, ct);
        if (observed is null) return false; // Worker never infers that an ambiguous/pending creation is safe to repeat.
        await FinalizeConfirmedGhnDispatchLockedAsync(shipmentId, "system:j04-carrier-reconciliation", observed, null, ct);
        return true;
    }

    internal async Task<bool> ProcessObservedCarrierStatusAsync(ObservedCarrierStatus observed, CancellationToken ct)
    {
        // Only internal authenticated carrier polling or the explicit isolated simulator may call this method.
        // Live observations must bind both provider identity and per-parcel reference, not merely a tracking number.
        if (!_shippingProvider.IsSimulated && (observed.ProviderName != _shippingProvider.ProviderName ||
            string.IsNullOrWhiteSpace(observed.ParcelReference))) return false;
        var reference = await _db.Shipments.AsNoTracking().SingleOrDefaultAsync(s => s.CarrierMode == CarrierMode.Ghn && s.TrackingCode == observed.TrackingCode &&
            (_shippingProvider.IsSimulated || s.ClientParcelReference == observed.ParcelReference), ct);
        if (reference is null) return false;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var provider = _shippingProvider.ProviderName;
        if (await _db.WebhookEvents.AnyAsync(w => w.ProviderName == provider && w.ExternalEventId == observed.Id, ct)) return false;
        var order = await LoadOrderFullAsync(reference.OrderId, ct);
        var shipment = order.Shipments.Single(s => s.Id == reference.Id);
        if (!_shippingProvider.IsSimulated && (shipment.ClientParcelReference != observed.ParcelReference ||
            shipment.TrackingCode != observed.TrackingCode || shipment.CarrierMode != CarrierMode.Ghn)) return false;
        var previous = shipment.Status;
        var lastObservedUtc = await _db.ShipmentEvents.Where(e => e.ShipmentId == shipment.Id)
            .MaxAsync(e => (DateTimeOffset?)e.OccurredAtUtc, ct);
        var observationFloor = shipment.DispatchInitiatedAtUtc ?? shipment.DispatchedAtUtc;
        bool valid = shipment.DispatchIntentState == DispatchIntentState.Confirmed &&
            observed.OccurredAtUtc >= observationFloor &&
            // In an ambiguous-create recovery the actual carrier event can precede our local
            // dispatch confirmation. Only later carrier transitions establish a strict ordering.
            (lastObservedUtc is null || previous == ShipmentStatus.Dispatched || observed.OccurredAtUtc >= lastObservedUtc) &&
            ((previous == ShipmentStatus.Dispatched && observed.Status is ShipmentStatus.InTransit or ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed or ShipmentStatus.Returned) ||
             (previous == ShipmentStatus.InTransit && observed.Status is ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed or ShipmentStatus.Returned) ||
             (previous == ShipmentStatus.DeliveryFailed && observed.Status is ShipmentStatus.InTransit or ShipmentStatus.Delivered or ShipmentStatus.Returned));
        // Live polling of an unchanged status must not grow event history (updated_date can vary for unrelated fields).
        if (!_shippingProvider.IsSimulated && !valid) return false;
        _db.WebhookEvents.Add(new WebhookEvent { ProviderName = provider, ExternalEventId = observed.Id, PayloadJson = JsonSerializer.Serialize(observed) });
        if (valid)
        {
            shipment.Status = observed.Status;
            _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = observed.Status.ToString(), Description = _shippingProvider.IsSimulated ? "Verified carrier observation (simulation)" : "Verified GHN status poll", OccurredAtUtc = observed.OccurredAtUtc });
            if (observed.Status == ShipmentStatus.Delivered)
            {
                shipment.DeliveredAtUtc = observed.OccurredAtUtc;
                if (order.Shipments.All(s => s.Status == ShipmentStatus.Delivered) && order.Status != OrderStatus.Completed)
                { order.Status = OrderStatus.Delivered; order.UpdatedAtUtc = DateTimeOffset.UtcNow; }
            }
            if (observed.Status is ShipmentStatus.DeliveryFailed or ShipmentStatus.Returned)
            {
                await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N25", observed.Id, "Shipment", shipment.Id.ToString(), $"/account/orders/{order.Id}?shipment={shipment.Id}", "Kiện hàng cần xử lý", "Shipment requires attention", CommerceNotifications.EmailMode.None, ct);
                await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N25", observed.Id, "Shipment", shipment.Id.ToString(), $"/seller/orders/{order.Id}?shipment={shipment.Id}", "Kiện hàng cần xử lý", "Shipment requires attention", CommerceNotifications.EmailMode.None, ct);
            }
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<ShipmentDto> FinalizeConfirmedGhnDispatchLockedAsync(
        Guid shipmentId, string sellerId, DispatchShipmentResult dispatch, long? actualCarrierFeeOverride, CancellationToken ct)
    {
        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

        var shipment = await _db.Shipments.Include(s => s.Events).FirstAsync(s => s.Id == shipmentId, ct);
        if (shipment.Status is ShipmentStatus.Dispatched or ShipmentStatus.Delivered)
        {
            await tx.CommitAsync(ct);
            return ToShipmentDto(shipment);
        }

        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        var shipmentReservations = await LoadShipmentCommittedReservationsAsync(order, shipment, ct);

        shipment.CarrierMode = CarrierMode.Ghn;
        shipment.CarrierName = dispatch.ProviderName;
        shipment.TrackingCode = dispatch.TrackingCode;
        shipment.ActualCarrierFeeVnd = actualCarrierFeeOverride ?? dispatch.ActualCarrierFeeVnd;
        shipment.DispatchIntentState = DispatchIntentState.Confirmed;
        shipment.LastExternalError = null;

        await ApplyDispatchedStateAndDeductStockAsync(order, shipment, shipmentReservations, sellerId, ct);
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    private async Task<List<StockReservation>> LoadShipmentCommittedReservationsAsync(Order order, Shipment shipment, CancellationToken ct)
    {
        var committedUndispatched = await _db.StockReservations
            .Where(r => r.OrderId == order.Id && r.IsCommitted && !r.IsDispatched && !r.IsReleased)
            .ToListAsync(ct);
        return committedUndispatched.Where(r =>
        {
            if (order.DeliveryMode != DeliveryMode.Split) return true;
            var isWave1 = shipment.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase);
            return isWave1 ? !r.IsBackorderAllocation : r.IsBackorderAllocation;
        }).ToList();
    }

    private static bool ShipmentHasCatalogItems(Order order, Shipment shipment) =>
        order.DeliveryMode != DeliveryMode.Split
            ? order.Items.Any(i => i.VariantId.HasValue)
            : (shipment.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase)
                ? order.Items.Any(i => i.VariantId.HasValue && !i.IsBackorder)
                : order.Items.Any(i => i.VariantId.HasValue && i.IsBackorder));

    private async Task ApplyDispatchedStateAndDeductStockAsync(
        Order order, Shipment shipment, List<StockReservation> shipmentReservations, string sellerId, CancellationToken ct)
    {
        // Q08: Seller bears ordinary shipping-cost variance; agreed customer shipping charge stays fixed!
        shipment.SellerVarianceVnd = (shipment.ActualCarrierFeeVnd ?? shipment.AgreedCustomerFeeVnd) - shipment.AgreedCustomerFeeVnd;
        shipment.Status = ShipmentStatus.Dispatched;
        shipment.DispatchedAtUtc = DateTimeOffset.UtcNow;
        _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = "DISPATCHED", Description = $"Dispatched via {shipment.CarrierName} ({shipment.TrackingCode})" });

        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N24", $"{shipment.Id}:dispatch",
            "Shipment", shipment.Id.ToString(), $"/account/orders/{order.Id}?shipment={shipment.Id}",
            "Kiện hàng đã được gửi đi", "Parcel dispatched", CommerceNotifications.EmailMode.Optional, ct);

        // Canonical physical stock & backorder capacity deduction at DISPATCH ONLY (each committed reservation deducted exactly once!)
        foreach (var r in shipmentReservations)
        {
            r.IsDispatched = true;
            var variant = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
            if (variant is null) continue;

            if (r.IsBackorderAllocation)
            {
                variant.BackorderUsedQty = Math.Max(0, variant.BackorderUsedQty - r.Quantity);
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    VariantId = variant.Id,
                    MovementType = InventoryMovementType.Dispatch,
                    QuantityDelta = -r.Quantity,
                    OnHandAfter = variant.OnHandQty,
                    ReservedAfter = variant.ReservedQty,
                    BackorderUsedAfter = variant.BackorderUsedQty,
                    ReferenceType = "Shipment",
                    ReferenceId = shipment.TrackingCode ?? shipment.Id.ToString(),
                    Reason = $"Backorder dispatch & capacity release for order {order.OrderNumber}",
                    ActorUserId = sellerId
                });
            }
            else
            {
                variant.CommittedQty = Math.Max(0, variant.CommittedQty - r.Quantity);
                variant.OnHandQty = Math.Max(0, variant.OnHandQty - r.Quantity);
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    VariantId = variant.Id,
                    MovementType = InventoryMovementType.Dispatch,
                    QuantityDelta = -r.Quantity,
                    OnHandAfter = variant.OnHandQty,
                    ReservedAfter = variant.ReservedQty,
                    BackorderUsedAfter = variant.BackorderUsedQty,
                    ReferenceType = "Shipment",
                    ReferenceId = shipment.TrackingCode ?? shipment.Id.ToString(),
                    Reason = $"Physical dispatch of order {order.OrderNumber}",
                    ActorUserId = sellerId
                });
            }
        }

        order.Status = order.Shipments.All(s => s.Status == ShipmentStatus.Dispatched || s.Status == ShipmentStatus.Delivered)
            ? OrderStatus.Shipped
            : OrderStatus.PartiallyShipped;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public async Task<ShipmentDto> MarkShipmentDeliveredAsync(Guid shipmentId, string sellerId, string? evidenceReference, CancellationToken ct)
    {
        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

        var shipment = await _db.Shipments.Include(s => s.Events).FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);

        if (order.Status is OrderStatus.Cancelled or OrderStatus.PendingPayment)
        {
            throw new DomainException("INVALID_ORDER_STATE", $"Cannot mark shipment delivered while order is {order.Status}.", StatusCodes.Status409Conflict);
        }

        if (shipment.Status == ShipmentStatus.Delivered)
        {
            await tx.CommitAsync(ct);
            return ToShipmentDto(shipment);
        }

        if (shipment.Status is not (ShipmentStatus.Dispatched or ShipmentStatus.InTransit))
        {
            throw new DomainException("INVALID_SHIPMENT_TRANSITION",
                $"Only Dispatched or InTransit shipments can be marked Delivered (current: {shipment.Status}).",
                StatusCodes.Status409Conflict);
        }

        if (shipment.CarrierMode == CarrierMode.Ghn && !_shippingProvider.IsSimulated)
            throw new DomainException("VERIFIED_CARRIER_EVENT_REQUIRED", "Live carrier delivery must be verified from the provider.", StatusCodes.Status409Conflict);
        if (shipment.CarrierMode == CarrierMode.ManualAlternate && string.IsNullOrWhiteSpace(evidenceReference))
            throw new DomainException("SELLER_DELIVERY_EVIDENCE_REQUIRED", "Manual carrier delivery requires Seller evidence.", StatusCodes.Status409Conflict);
        if (!string.IsNullOrWhiteSpace(evidenceReference))
            _db.AuditEvents.Add(new AuditEvent { ActorUserId = sellerId, ActorRole = AppRoles.Seller, EntityType = "Shipment", EntityId = shipment.Id.ToString(), Action = "SellerDeliveryEvidence", DetailsJson = JsonSerializer.Serialize(new { EvidenceReference = evidenceReference.Trim() }) });
        var now = DateTimeOffset.UtcNow;
        shipment.Status = ShipmentStatus.Delivered;
        shipment.DeliveredAtUtc = now;
        _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = "DELIVERED", Description = "Marked delivered." });
        if (order.Shipments.All(s => s.Status == ShipmentStatus.Delivered) && order.Status != OrderStatus.Completed)
        {
            order.Status = OrderStatus.Delivered;
            order.UpdatedAtUtc = now;
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> ReportShipmentExceptionAsync(Guid shipmentId, string sellerId, ReportShipmentExceptionRequest req, CancellationToken ct)
    {
        if (req.Status is not (ShipmentStatus.DeliveryFailed or ShipmentStatus.Returned) || string.IsNullOrWhiteSpace(req.EvidenceReference) || string.IsNullOrWhiteSpace(req.Reason))
            throw new DomainException("INVALID_SHIPMENT_EXCEPTION", "A failed or returned shipment requires evidence and reason.");
        var reference = await _db.Shipments.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shipmentId, ct) ?? throw new KeyNotFoundException("Shipment not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var shipment = await _db.Shipments.Include(s => s.Events).SingleAsync(s => s.Id == shipmentId, ct);
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        if (shipment.CarrierMode == CarrierMode.Ghn && !_shippingProvider.IsSimulated)
            throw new DomainException("VERIFIED_CARRIER_EVENT_REQUIRED", "Live carrier status must be reconciled through verified provider evidence.", StatusCodes.Status409Conflict);
        if (shipment.Status == req.Status) return ToShipmentDto(shipment);
        if (shipment.DispatchIntentState != DispatchIntentState.Confirmed || shipment.Status is not (ShipmentStatus.Dispatched or ShipmentStatus.InTransit or ShipmentStatus.DeliveryFailed))
            throw new DomainException("INVALID_SHIPMENT_TRANSITION", "Only confirmed handed-off parcels may be marked failed/returned.", StatusCodes.Status409Conflict);
        if (shipment.Status == ShipmentStatus.DeliveryFailed && req.Status != ShipmentStatus.Returned)
            throw new DomainException("INVALID_SHIPMENT_TRANSITION", "Failed shipment can only be marked returned here.", StatusCodes.Status409Conflict);
        var ev = new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = req.Status.ToString(), Description = "Carrier exception evidence recorded." };
        _db.ShipmentEvents.Add(ev);
        shipment.Status = req.Status;
        _db.AuditEvents.Add(new AuditEvent { ActorUserId = sellerId, ActorRole = AppRoles.Seller, EntityType = "Shipment", EntityId = shipment.Id.ToString(), Action = "ShipmentException",
            DetailsJson = JsonSerializer.Serialize(new { req.Status, req.EvidenceReference, req.Reason }) });
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N25", ev.Id.ToString(), "Shipment", shipment.Id.ToString(),
            $"/account/orders/{order.Id}?shipment={shipment.Id}", "Kiện hàng cần xử lý", "Shipment requires attention", CommerceNotifications.EmailMode.None, ct);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N25", ev.Id.ToString(), "Shipment", shipment.Id.ToString(),
            $"/seller/orders/{order.Id}?shipment={shipment.Id}", "Kiện hàng cần xử lý", "Shipment requires attention", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> CustomerConfirmReceiptAsync(Guid shipmentId, string customerId, CancellationToken ct)
    {
        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

        var shipment = await _db.Shipments.Include(s => s.Events).FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);
        if (order.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("Cannot confirm receipt for another customer's order.");
        }

        if (order.Status is OrderStatus.Cancelled or OrderStatus.PendingPayment)
        {
            throw new DomainException("INVALID_ORDER_STATE", $"Cannot confirm receipt while order is {order.Status}.", StatusCodes.Status409Conflict);
        }

        if (shipment.Status is ShipmentStatus.PendingDispatch or ShipmentStatus.DeliveryFailed or ShipmentStatus.Returned)
        {
            throw new DomainException("SHIPMENT_NOT_DELIVERED",
                $"Cannot confirm receipt when shipment status is {shipment.Status}. Shipment must be Dispatched or Delivered.",
                StatusCodes.Status409Conflict);
        }

        if (shipment.Status != ShipmentStatus.Delivered && (shipment.CarrierMode == CarrierMode.ManualAlternate || !_shippingProvider.IsSimulated))
            throw new DomainException("SELLER_DELIVERY_EVIDENCE_REQUIRED", "Carrier/Seller delivery evidence must be recorded before customer confirmation.", StatusCodes.Status409Conflict);
        var now = DateTimeOffset.UtcNow;
        if (shipment.Status is ShipmentStatus.Dispatched or ShipmentStatus.InTransit)
        {
            shipment.Status = ShipmentStatus.Delivered;
            shipment.DeliveredAtUtc ??= now;
            _db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = shipment.Id, StatusCode = "CUSTOMER_CONFIRMED_DELIVERY", Description = "Customer confirmed parcel delivery." });
        }

        shipment.CustomerConfirmedReceipt = true;
        if (order.Shipments.All(s => s.Status == ShipmentStatus.Delivered) && order.Status != OrderStatus.Completed)
        {
            order.Status = OrderStatus.Delivered;
            order.UpdatedAtUtc = now;
        }

        // Complete order & derive spend ledger ONLY when ALL shipments are delivered+confirmed AND ALL customer obligations are settled
        // (Customer COD collection satisfies customer liability; carrier-to-seller remittance is separate per FR-20)
        await TryCompleteOrderAndRecordSpendLedgerAsync(order, now, "Derived from customer-confirmed completed order", ct);


        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment, false);
    }

    public async Task<ShipmentDto> RecordCodCollectionAsync(Guid shipmentId, string sellerId, RecordCodCollectionRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.EvidenceReference))
        {
            throw new DomainException("EVIDENCE_REQUIRED", "A non-blank courier POD / collection evidence reference is required.");
        }
        if (req.CollectedAmountVnd <= 0)
        {
            throw new DomainException("INVALID_COD_AMOUNT", "Collected COD amount must be greater than 0 VND.");
        }

        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");
        var order = await LoadOrderFullAsync(shipment.OrderId, ct);

        if (shipment.CodExpectedVnd <= 0)
        {
            throw new DomainException("NO_COD_EXPECTED", "This shipment does not have a COD balance.");
        }
        if (shipment.Status != ShipmentStatus.Delivered)
        {
            throw new DomainException("SHIPMENT_NOT_DELIVERED",
                $"COD collection can only be recorded after shipment is Delivered (current: {shipment.Status}).",
                StatusCodes.Status409Conflict);
        }
        if (shipment.CodStatus != CodStatus.PendingCollection || await _db.CodCollections.AnyAsync(c => c.ShipmentId == shipment.Id, ct))
        {
            throw new DomainException("COD_ALREADY_COLLECTED", $"COD collection cannot be recorded in status {shipment.CodStatus}.", StatusCodes.Status409Conflict);
        }

        // Exact expected COD check: mismatches are logged explicitly as Unmatched discrepancies in Seller Action Center (never falsely paid!)
        if (req.CollectedAmountVnd != shipment.CodExpectedVnd)
        {
            var discrepancyTx = new PaymentTransaction
            {
                OrderId = null,
                ProviderName = "CodDiscrepancy",
                ProviderTransactionId = $"COD-DIFF-{shipment.Id:N}-{Guid.NewGuid().ToString("N")[..6]}",
                PaymentReference = $"COD-DIFF:{order.OrderNumber}:{shipment.Id:N}",
                AmountVnd = req.CollectedAmountVnd,
                Status = PaymentTransactionStatus.Unmatched,
                IsSimulated = true,
                RawPayloadJson = JsonSerializer.Serialize(new
                {
                    shipment.Id,
                    order.OrderNumber,
                    ExpectedCodVnd = shipment.CodExpectedVnd,
                    CollectedCodVnd = req.CollectedAmountVnd,
                    EvidenceReference = req.EvidenceReference.Trim(),
                    SellerId = sellerId
                })
            };
            _db.PaymentTransactions.Add(discrepancyTx);
            _db.AuditEvents.Add(new AuditEvent
            {
                ActorUserId = sellerId,
                ActorRole = AppRoles.Seller,
                EntityType = "Shipment",
                EntityId = shipment.Id.ToString(),
                Action = "CodCollectionDiscrepancy",
                DetailsJson = discrepancyTx.RawPayloadJson
            });
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N27", discrepancyTx.Id.ToString(),
                "Shipment", shipment.Id.ToString(), $"/seller/orders/{order.Id}?shipment={shipment.Id}",
                "COD cần đối soát", "COD discrepancy requires reconciliation", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            throw new DomainException("COD_AMOUNT_MISMATCH",
                $"Collected COD ({req.CollectedAmountVnd:N0} VND) does not match expected COD ({shipment.CodExpectedVnd:N0} VND). Discrepancy logged to Seller Action Center.",
                StatusCodes.Status409Conflict);
        }

        _db.CodCollections.Add(new CodCollection
        {
            ShipmentId = shipment.Id,
            CollectedAmountVnd = req.CollectedAmountVnd,
            EvidenceReference = req.EvidenceReference.Trim()
        });
        shipment.CodStatus = CodStatus.CollectedPendingRemittance;

        // Customer COD liability is satisfied upon verified courier collection (distinct from courier->seller remittance per FR-20)
        // Strictly allocate capped to remaining unpaid COD obligation & remaining unpaid order balance
        long allocated = 0;
        var codOb = order.Obligations.FirstOrDefault(o => o.Type == ObligationType.CodBalance && o.Status != ObligationStatus.Paid);
        if (codOb is not null)
        {
            var remainingOb = Math.Max(0, codOb.AmountVnd - codOb.PaidAmountVnd);
            allocated = Math.Min(req.CollectedAmountVnd, remainingOb);
            codOb.PaidAmountVnd += allocated;
            codOb.Status = codOb.PaidAmountVnd >= codOb.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;
        }
        else
        {
            var remainingOrder = Math.Max(0, order.TotalAmountVnd - order.PaidAmountVnd);
            allocated = Math.Min(req.CollectedAmountVnd, remainingOrder);
        }
        order.PaidAmountVnd += allocated;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;

        // If customer had already confirmed receipt of all delivered shipments before COD POD arrived, complete & derive ledger now
        await TryCompleteOrderAndRecordSpendLedgerAsync(order, order.UpdatedAtUtc, "Derived from COD-settled completed order", ct);

        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N27", $"{shipment.Id}:collection",
            "Shipment", shipment.Id.ToString(), $"/seller/orders/{order.Id}?shipment={shipment.Id}",
            "COD chờ đối soát chuyển tiền", "COD awaiting carrier remittance", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    public async Task<ShipmentDto> RecordCodRemittanceAsync(Guid shipmentId, string sellerId, RecordCodRemittanceRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.BankReference))
        {
            throw new DomainException("BANK_REFERENCE_REQUIRED", "A non-blank bank settlement reference is required for COD remittance.");
        }
        if (req.RemittedAmountVnd <= 0)
        {
            throw new DomainException("INVALID_REMITTANCE_AMOUNT", "Remitted COD amount must be greater than 0 VND.");
        }

        var shipmentRef = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(shipmentRef.OrderId, ct);

        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new KeyNotFoundException("Shipment not found.");

        if (shipment.CodStatus == CodStatus.Remitted || await _db.CodRemittances.AnyAsync(r => r.ShipmentId == shipment.Id, ct))
        {
            throw new DomainException("COD_ALREADY_REMITTED", "COD remittance has already been recorded for this shipment.", StatusCodes.Status409Conflict);
        }
        if (shipment.CodStatus != CodStatus.CollectedPendingRemittance)
        {
            throw new DomainException("COD_NOT_COLLECTED", "COD collection must be recorded before courier remittance.", StatusCodes.Status409Conflict);
        }

        var collection = await _db.CodCollections.FirstOrDefaultAsync(c => c.ShipmentId == shipment.Id, ct)
            ?? throw new DomainException("COD_NOT_COLLECTED", "No verified COD collection record found for this shipment.", StatusCodes.Status409Conflict);

        if (req.RemittedAmountVnd != collection.CollectedAmountVnd)
        {
            throw new DomainException("COD_REMITTANCE_MISMATCH",
                $"Remitted amount ({req.RemittedAmountVnd:N0} VND) must match verified collected COD ({collection.CollectedAmountVnd:N0} VND); over-remittance or partial mismatch is rejected.",
                StatusCodes.Status409Conflict);
        }

        _db.CodRemittances.Add(new CodRemittance
        {
            ShipmentId = shipment.Id,
            RemittedAmountVnd = req.RemittedAmountVnd,
            BankReference = req.BankReference.Trim()
        });
        shipment.CodStatus = CodStatus.Remitted;
        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "Shipment",
            EntityId = shipment.Id.ToString(),
            Action = "RecordCodRemittance",
            DetailsJson = JsonSerializer.Serialize(new { shipment.Id, req.RemittedAmountVnd, BankReference = req.BankReference.Trim() })
        });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToShipmentDto(shipment);
    }

    internal async Task AcquireOrderLockAsync(Guid orderId, CancellationToken ct)
    {
        var bytes = orderId.ToByteArray();
        var lockKey = BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    private async Task TryCompleteOrderAndRecordSpendLedgerAsync(Order order, DateTimeOffset nowUtc, string reasonPrefix, CancellationToken ct)
    {
        if (order.Status == OrderStatus.Completed) return;

        var allFulfilledAndConfirmed = order.Shipments.Count > 0 &&
            order.Shipments.All(s => s.Status == ShipmentStatus.Delivered && s.CustomerConfirmedReceipt);
        if (!allFulfilledAndConfirmed) return;

        var allObligationsSettled = order.Obligations.All(o =>
            o.Status is ObligationStatus.Paid or ObligationStatus.Cancelled or ObligationStatus.Expired);
        var allCodCollected = order.Shipments
            .Where(s => s.CodExpectedVnd > 0)
            .All(s => s.CodStatus is CodStatus.CollectedPendingRemittance or CodStatus.Remitted);
        var paidInFull = order.PaidAmountVnd >= order.TotalAmountVnd;

        if (!allObligationsSettled || !allCodCollected || !paidInFull) return;

        order.Status = OrderStatus.Completed;
        order.UpdatedAtUtc = nowUtc;

        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N26", order.Id.ToString(),
            "Order", order.Id.ToString(), $"/account/orders/{order.Id}", "Đơn hàng đã hoàn tất", "Order completed", CommerceNotifications.EmailMode.Optional, ct);

        var netGoodsVnd = Math.Max(0, order.SubtotalVnd - order.VoucherDiscountVnd);
        var ledgerKey = $"order-complete:{order.Id:N}";
        if (netGoodsVnd > 0 && !await _db.SpendLedgerEntries.AnyAsync(e => e.IdempotencyKey == ledgerKey, ct))
        {
            var (weekKey, monthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(nowUtc);
            _db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = order.CustomerId,
                OrderId = order.Id,
                SignedAmountVnd = netGoodsVnd,
                PeriodWeekKey = weekKey,
                PeriodMonthKey = monthKey,
                Reason = $"{reasonPrefix} {order.OrderNumber}",
                IdempotencyKey = ledgerKey,
                OccurredAtUtc = nowUtc,
                RecordedAtUtc = DateTimeOffset.UtcNow
            });
        }
    }

    // --- After-Sales & Refunds (Inspection-Gated Restock + Refund Cap) ---
    public async Task<AfterSalesCaseDto> OpenAfterSalesCaseAsync(string userId, string role, OpenAfterSalesCaseRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(req.OrderId, ct);
        if (role != AppRoles.Seller && role != AppRoles.Customer)
        {
            throw new UnauthorizedAccessException("Only Seller or owning Customer may open after-sales cases (ADR-08).");
        }
        var order = await LoadOrderFullAsync(req.OrderId, ct);
        if (role == AppRoles.Customer && order.CustomerId != userId)
        {
            throw new UnauthorizedAccessException("Cannot open a case for another customer's order.");
        }

        if (req.Type == AfterSalesType.Exchange)
            throw new DomainException("USE_EXCHANGE_WORKFLOW", "Open an exchange through the line-specific exchange workflow.");
        if (req.Type == AfterSalesType.Return)
        {
            var item = req.OrderItemId.HasValue ? order.Items.SingleOrDefault(x => x.Id == req.OrderItemId.Value) : null;
            if (item is null || !req.AffectedQty.HasValue || req.AffectedQty <= 0 || req.AffectedQty > item.Quantity)
                throw new DomainException("ITEM_QUANTITY_REQUIRED", "Specify the exact purchased line and return quantity.");
            EnsureReturnLineDelivered(order, item);
            var alreadyClaimed = await _db.AfterSalesCases.Where(c => c.OrderId == order.Id && c.OrderItemId == item.Id &&
                (c.Status != AfterSalesStatus.Rejected || c.StockRestored || c.ReplacementDispatchedAtUtc.HasValue)).SumAsync(c => c.AffectedQty, ct);
            if (alreadyClaimed + req.AffectedQty > item.Quantity)
                throw new DomainException("EXCEEDS_REMAINING_ITEM_QTY", "Return quantity exceeds the remaining eligible line quantity.", StatusCodes.Status409Conflict);
        }
        var c = new AfterSalesCase
        {
            OrderId = order.Id,
            OpenedByUserId = userId,
            Type = req.Type,
            OrderItemId = req.Type == AfterSalesType.Return ? req.OrderItemId : null,
            AffectedQty = req.Type == AfterSalesType.Return ? req.AffectedQty!.Value : 0,
            Status = AfterSalesStatus.Open,
            Reason = req.Reason.Trim()
        };
        _db.AfterSalesCases.Add(c);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N28", c.Id.ToString(), "AfterSalesCase", c.Id.ToString(),
            $"/seller/after-sales/{c.Id}", "Yêu cầu hậu mãi mới", "New after-sales case", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCaseDto(c);
    }

    public async Task<AfterSalesCaseDto> ResolveAfterSalesCaseAsync(Guid caseId, string sellerId, ResolveAfterSalesCaseRequest req, CancellationToken ct)
    {
        var caseRef = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId, ct)
            ?? throw new KeyNotFoundException("After-sales case not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await AcquireOrderLockAsync(caseRef.OrderId, ct);

        var c = await _db.AfterSalesCases.FirstOrDefaultAsync(x => x.Id == caseId, ct)
            ?? throw new KeyNotFoundException("After-sales case not found.");
        if (c.Status is AfterSalesStatus.Resolved or AfterSalesStatus.Rejected)
        {
            throw new DomainException("CASE_ALREADY_CLOSED", $"After-sales case is already closed ({c.Status}).", StatusCodes.Status409Conflict);
        }

        if (c.Type == AfterSalesType.Exchange) throw new DomainException("USE_EXCHANGE_WORKFLOW", "Use exchange inspection and replacement workflow.", StatusCodes.Status409Conflict);
        if (c.Type == AfterSalesType.DeadlineDelay) throw new DomainException("USE_DELAY_WORKFLOW", "Use the versioned deadline decision workflow.", StatusCodes.Status409Conflict);
        var validTransition = c.Status switch
        {
            AfterSalesStatus.Open => req.NewStatus is AfterSalesStatus.UnderReview or AfterSalesStatus.InspectionPending or AfterSalesStatus.Approved or AfterSalesStatus.Rejected or AfterSalesStatus.Resolved,
            AfterSalesStatus.UnderReview => req.NewStatus is AfterSalesStatus.InspectionPending or AfterSalesStatus.Approved or AfterSalesStatus.Rejected or AfterSalesStatus.Resolved,
            AfterSalesStatus.InspectionPending => req.NewStatus is AfterSalesStatus.Approved or AfterSalesStatus.Rejected or AfterSalesStatus.Resolved,
            AfterSalesStatus.Approved => req.NewStatus == AfterSalesStatus.Resolved,
            _ => false
        };
        if (!validTransition)
            throw new DomainException("INVALID_AFTER_SALES_TRANSITION", "After-sales decisions cannot be reversed or replayed through a generic status update.", StatusCodes.Status409Conflict);
        if (req.NewStatus == AfterSalesStatus.Rejected &&
            (c.StockRestored || c.ReplacementDispatchedAtUtc.HasValue ||
             await _db.RefundRecords.AnyAsync(r => r.AfterSalesCaseId == c.Id && r.Status != RefundStatus.Rejected, ct)))
            throw new DomainException("CASE_IRREVERSIBLE_EFFECT", "A case with stock or financial effects cannot be rejected.", StatusCodes.Status409Conflict);
        if (req.NewStatus == AfterSalesStatus.Resolved &&
            await _db.RefundRecords.AnyAsync(r => r.AfterSalesCaseId == c.Id && r.Status != RefundStatus.Executed &&
                r.Status != RefundStatus.Reconciled && r.Status != RefundStatus.Rejected, ct))
            throw new DomainException("CASE_REFUND_PENDING", "Resolve this case only after its refund obligations are settled.", StatusCodes.Status409Conflict);
        var order = await LoadOrderFullAsync(c.OrderId, ct);
        var now = DateTimeOffset.UtcNow;

        if (c.Type == AfterSalesType.Cancellation && req.NewStatus is AfterSalesStatus.Approved or AfterSalesStatus.Resolved)
        {
            if (c.Status != AfterSalesStatus.Approved)
            {
                if (order.Status == OrderStatus.Cancelled)
                    throw new DomainException("ORDER_ALREADY_CANCELLED", "Order is already cancelled; reconcile its existing case.", StatusCodes.Status409Conflict);
                // Started production requires a policy-backed, customer-approved cost resolution. The generic case has no such evidence.
                if (order.Items.Any(i => (i.IsCustom || i.IsBackorder) && i.PreparationStatus != ItemPreparationStatus.Pending) ||
                    await _db.CustomDesignRequests.AnyAsync(r => r.ConvertedOrderId == order.Id && r.ProductionStartedAtUtc != null, ct))
                    throw new DomainException("CANCELLATION_POLICY_PROPOSAL_REQUIRED", "Started production requires a policy-backed agreed resolution before cancellation.", StatusCodes.Status409Conflict);
                await StagePreDispatchCancellationAsync(order, sellerId, now, ct);
                var reserved = await _db.RefundRecords.Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected)
                    .SumAsync(r => (long?)r.AmountVnd, ct) ?? 0;
                var refundable = Math.Max(0, order.PaidAmountVnd - reserved);
                if (refundable > 0)
                {
                    if (req.NewStatus == AfterSalesStatus.Resolved)
                        throw new DomainException("CASE_REFUND_PENDING", "Approve cancellation first and settle the refund before resolution.", StatusCodes.Status409Conflict);
                    _db.RefundRecords.Add(new RefundRecord { OrderId = order.Id, AfterSalesCaseId = c.Id,
                        IdempotencyKey = $"cancellation-paid:{c.Id:N}", AmountVnd = refundable, Status = RefundStatus.PendingApproval,
                        ExecutionMode = "Manual" });
                    await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N31", $"{c.Id}:cancellation-refund-review",
                        "AfterSalesCase", c.Id.ToString(), $"/seller/after-sales/{c.Id}", "Cần đối soát hoàn tiền hủy đơn", "Cancelled order needs refund review", CommerceNotifications.EmailMode.None, ct);
                }
                var custom = await _db.CustomDesignRequests.Where(r => r.ConvertedOrderId == order.Id).ToListAsync(ct);
                foreach (var request in custom) { request.Status = CustomRequestStatus.Cancelled; request.UpdatedAtUtc = now; }
            }
        }
        else if (req.RestoreStockIfEligible && req.InspectionPassed && !c.StockRestored)
        {
            if (c.Type != AfterSalesType.Return || !c.OrderItemId.HasValue || c.AffectedQty <= 0 || req.NewStatus is not (AfterSalesStatus.Approved or AfterSalesStatus.Resolved))
                throw new DomainException("RETURN_LINE_INSPECTION_REQUIRED", "Stock restoration requires inspected return of a specific purchased line.", StatusCodes.Status409Conflict);
            var targetItem = order.Items.SingleOrDefault(i => i.Id == c.OrderItemId.Value && i.VariantId.HasValue && !i.IsCustom)
                ?? throw new DomainException("RETURN_NOT_STOCK_ITEM", "This returned line does not represent restockable catalog stock.");
            EnsureReturnLineDelivered(order, targetItem);
            if (c.AffectedQty > targetItem.Quantity) throw new DomainException("INVALID_QTY", "Return quantity exceeds line quantity.");
            c.ReturnReceivedAtUtc ??= now;
            var variant = await _db.ProductVariants.SingleAsync(v => v.Id == targetItem.VariantId!.Value, ct);
            variant.OnHandQty += c.AffectedQty;
            _db.InventoryMovements.Add(new InventoryMovement { VariantId = variant.Id, MovementType = InventoryMovementType.Restock,
                QuantityDelta = c.AffectedQty, OnHandAfter = variant.OnHandQty, ReservedAfter = variant.ReservedQty,
                BackorderUsedAfter = variant.BackorderUsedQty, ReferenceType = "AfterSalesCase", ReferenceId = c.Id.ToString(),
                Reason = "Specific returned line passed inspection", ActorUserId = sellerId });
            c.StockRestored = true;
        }

        c.Status = req.NewStatus;
        c.InspectionPassed |= req.InspectionPassed;
        c.ResolutionNotes = req.ResolutionNotes?.Trim();
        c.UpdatedAtUtc = now;
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N29", $"{c.Id}:{c.Status}:{now:O}",
            "AfterSalesCase", c.Id.ToString(), $"/account/after-sales/{c.Id}", "Yêu cầu hậu mãi được cập nhật", "After-sales case updated", CommerceNotifications.EmailMode.Optional, ct);
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCaseDto(c);
    }

    // Catalog lines are assigned to canonical combined / stocked / made-to-order waves at checkout.
    private static void EnsureReturnLineDelivered(Order order, OrderItem item)
    {
        var relevant = order.Shipments.Where(s => order.DeliveryMode != DeliveryMode.Split ||
            (s.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase) ? !item.IsBackorder && !item.IsCustom : item.IsBackorder || item.IsCustom)).ToList();
        if (relevant.Count != 1 || relevant[0].Status is not (ShipmentStatus.Delivered or ShipmentStatus.Returned))
            throw new DomainException("RETURN_NOT_ELIGIBLE", "Only the purchased line in its delivered or physically returned parcel is eligible.", StatusCodes.Status409Conflict);
    }

    // Shared by seller-approved cancellation and customer rejection of a delay. Caller owns the transaction and order lock.
    internal async Task StagePreDispatchCancellationAsync(Order order, string actorId, DateTimeOffset now, CancellationToken ct)
    {
        // Never allow cancellation while dispatch is pending/unknown external OR after dispatch!
        if (order.Shipments.Any(s => s.DispatchIntentState is DispatchIntentState.PendingExternal or DispatchIntentState.UnknownExternal))
        {
            throw new DomainException("CANNOT_CANCEL_PENDING_DISPATCH",
                "Cannot approve cancellation while a shipment has a pending or unknown external carrier dispatch; reconcile dispatch first.",
                StatusCodes.Status409Conflict);
        }
        if (order.Shipments.Any(s => s.DispatchIntentState == DispatchIntentState.Confirmed || s.Status != ShipmentStatus.PendingDispatch))
        {
            throw new DomainException("CANNOT_CANCEL_AFTER_DISPATCH",
                "Cannot approve cancellation after a shipment has been dispatched; open a Return case instead.",
                StatusCodes.Status409Conflict);
        }

        order.Status = OrderStatus.Cancelled;
        order.UpdatedAtUtc = now;

        // Release BOTH un-committed (ReservedQty) AND committed-but-undispatched (CommittedQty) + BackorderUsedQty ONCE;
        // NEVER restock OnHandQty for undispatched units!
        var undispatchedRes = await _db.StockReservations
            .Where(r => r.OrderId == order.Id && !r.IsDispatched && !r.IsReleased)
            .ToListAsync(ct);
        foreach (var r in undispatchedRes)
        {
            var v = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
            if (v is not null)
            {
                if (r.IsBackorderAllocation) v.BackorderUsedQty = Math.Max(0, v.BackorderUsedQty - r.Quantity);
                else if (r.IsCommitted) v.CommittedQty = Math.Max(0, v.CommittedQty - r.Quantity);
                else v.ReservedQty = Math.Max(0, v.ReservedQty - r.Quantity);

                _db.InventoryMovements.Add(new InventoryMovement
                {
                    VariantId = v.Id,
                    MovementType = InventoryMovementType.Release,
                    QuantityDelta = r.Quantity,
                    OnHandAfter = v.OnHandQty,
                    ReservedAfter = v.ReservedQty,
                    BackorderUsedAfter = v.BackorderUsedQty,
                    ReferenceType = "CancellationCase",
                    ReferenceId = order.OrderNumber,
                    Reason = $"Pre-dispatch cancellation released {(r.IsCommitted ? "committed" : "reserved")} stock",
                    ActorUserId = actorId
                });
            }
            r.IsReleased = true;
        }

        // Restore vouchers ONCE
        var redemptions = await _db.VoucherRedemptions.Where(vr => vr.OrderId == order.Id).ToListAsync(ct);
        if (redemptions.Count > 0)
        {
            var vIds = redemptions.Select(vr => vr.VoucherId).Distinct().ToList();
            var vMap = await _db.Vouchers.Where(v => vIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
            foreach (var vr in redemptions)
            {
                if (vMap.TryGetValue(vr.VoucherId, out var vch))
                    vch.UsedCount = Math.Max(0, vch.UsedCount - 1);
            }
            _db.VoucherRedemptions.RemoveRange(redemptions);
                foreach (var redemption in redemptions)
                    await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N34", $"{redemption.Id}:restored",
                        "Voucher", redemption.VoucherId.ToString(), "/account/vouchers", "Lượt dùng voucher đã được hoàn lại", "Voucher use restored", CommerceNotifications.EmailMode.Optional, ct);
        }
        var outstanding = await _db.PaymentObligations.Where(o => o.OrderId == order.Id &&
            (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid || o.Status == ObligationStatus.AwaitingCustomerApproval)).ToListAsync(ct);
        foreach (var obligation in outstanding) obligation.Status = ObligationStatus.Cancelled;
    }

    public async Task<RefundRecordDto> CreateAndExecuteRefundAsync(string sellerId, CreateRefundRequest req, CancellationToken ct)
    {
        if (req.AmountVnd <= 0)
        {
            throw new DomainException("INVALID_REFUND_AMOUNT", "Refund amount must be greater than 0 VND.");
        }

        var trimmedKey = req.IdempotencyKey.Trim();
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(req.OrderId, ct);

        var existing = await _db.RefundRecords.FirstOrDefaultAsync(r => r.IdempotencyKey == trimmedKey, ct);
        if (existing is not null)
        {
            if (existing.OrderId != req.OrderId || existing.AfterSalesCaseId != req.AfterSalesCaseId ||
                existing.AmountVnd != req.AmountVnd ||
                !string.Equals(existing.ExecutionMode, req.ExecutionMode, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainException("IDEMPOTENCY_KEY_CONFLICT",
                    "IdempotencyKey was already used with a different refund payload.",
                    StatusCodes.Status409Conflict);
            }
            await tx.CommitAsync(ct);
            return ToRefundDto(existing);
        }

        var order = await LoadOrderFullAsync(req.OrderId, ct);
        if (req.AfterSalesCaseId.HasValue)
        {
            var linked = await _db.AfterSalesCases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == req.AfterSalesCaseId && c.OrderId == order.Id, ct)
                ?? throw new DomainException("REFUND_CASE_ORDER_MISMATCH", "Refund case does not belong to this order.", StatusCodes.Status403Forbidden);
            if (linked.Status is not (AfterSalesStatus.Approved or AfterSalesStatus.Resolved) || (linked.Type == AfterSalesType.Exchange && !linked.InspectionPassed))
                throw new DomainException("REFUND_CASE_NOT_APPROVED", "Refund requires an approved or resolved eligible case.", StatusCodes.Status409Conflict);
        }
        // Cap strictly across ALL non-rejected RefundRecords (PendingApproval + Approved + Executed) — never double-subtract!
        var reservedOrExecutedVnd = await _db.RefundRecords
            .Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected)
            .SumAsync(r => r.AmountVnd, ct);
        var refundableBalance = Math.Max(0, order.PaidAmountVnd - reservedOrExecutedVnd);
        if (req.AmountVnd > refundableBalance)
        {
            throw new DomainException("REFUND_EXCEEDS_PAID_BALANCE",
                $"Requested refund ({req.AmountVnd} VND) exceeds remaining refundable balance ({refundableBalance} VND after reserving {reservedOrExecutedVnd} VND).");
        }

        if (req.AfterSalesCaseId.HasValue)
            await EnsureCaseRefundCapAsync(await _db.AfterSalesCases.AsNoTracking().SingleAsync(c => c.Id == req.AfterSalesCaseId, ct), req.AmountVnd, null, ct);

        // Q11 honesty: Manual refunds start as Approved (reserved, awaiting bank transfer proof);
        // order.RefundedAmountVnd increments ONLY when a refund is actually Executed (no fake payout!).
        var isManual = string.Equals(req.ExecutionMode, "Manual", StringComparison.OrdinalIgnoreCase);
        if (!isManual && (!string.Equals(req.ExecutionMode, "Simulated", StringComparison.OrdinalIgnoreCase) || !_paymentProvider.IsSimulated))
            throw new DomainException("REFUND_PROVIDER_NOT_VERIFIED", "Only manual bank-confirmed payout is enabled for live payments; simulated payout is test-only.", StatusCodes.Status409Conflict);
        var nowUtc = DateTimeOffset.UtcNow;
        var refund = new RefundRecord
        {
            OrderId = order.Id,
            AfterSalesCaseId = req.AfterSalesCaseId,
            IdempotencyKey = trimmedKey,
            AmountVnd = req.AmountVnd,
            Status = isManual ? RefundStatus.Approved : RefundStatus.Executed,
            ExecutionMode = req.ExecutionMode,
            ExternalReference = isManual ? null : $"REF-SIM-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
            ApprovedByUserId = sellerId,
            ExecutedAtUtc = isManual ? null : nowUtc
        };
        _db.RefundRecords.Add(refund);

        if (!isManual)
        {
            order.RefundedAmountVnd += req.AmountVnd;
            order.UpdatedAtUtc = nowUtc;
            await RecordCappedRefundSpendLedgerReversalAsync(order, refund, nowUtc, "Refund reversal", ct);
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N30", refund.Id.ToString(),
                "RefundRecord", refund.Id.ToString(), $"/account/orders/{order.Id}", "Hoàn tiền đã thực hiện", "Refund executed", CommerceNotifications.EmailMode.Essential, ct);
        }
        else
        {
            order.UpdatedAtUtc = nowUtc;
        }


        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToRefundDto(refund);
    }

    public async Task<RefundRecordDto> ApprovePendingRefundAsync(Guid refundId, string sellerId, CancellationToken ct)
    {
        var refundRef = await _db.RefundRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == refundId, ct)
            ?? throw new KeyNotFoundException("Refund record not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(refundRef.OrderId, ct);

        var refund = await _db.RefundRecords.FirstOrDefaultAsync(r => r.Id == refundId, ct)
            ?? throw new KeyNotFoundException("Refund record not found.");
        if (refund.Status != RefundStatus.PendingApproval)
        {
            throw new DomainException("INVALID_REFUND_STATE", $"Only PendingApproval refunds can be approved (current: {refund.Status}).", StatusCodes.Status409Conflict);
        }

        if (refund.AfterSalesCaseId.HasValue)
        {
            var linked = await _db.AfterSalesCases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == refund.AfterSalesCaseId && c.OrderId == refund.OrderId, ct)
                ?? throw new DomainException("REFUND_CASE_ORDER_MISMATCH", "Refund case does not belong to this order.", StatusCodes.Status403Forbidden);
            var failedInspectionDelta = linked.Type == AfterSalesType.Exchange && linked.Status == AfterSalesStatus.Rejected &&
                refund.IdempotencyKey == $"exchange-rejected-paid-delta:{linked.Id:N}" && linked.DeltaObligationId.HasValue &&
                await _db.PaymentObligations.AnyAsync(o => o.Id == linked.DeltaObligationId && o.OrderId == linked.OrderId && o.PaidAmountVnd >= refund.AmountVnd, ct);
            if (!failedInspectionDelta && (linked.Status is not (AfterSalesStatus.Approved or AfterSalesStatus.Resolved) || (linked.Type == AfterSalesType.Exchange && !linked.InspectionPassed)))
                throw new DomainException("REFUND_CASE_NOT_APPROVED", "Refund requires an approved or resolved eligible case.", StatusCodes.Status409Conflict);
            if (!failedInspectionDelta) await EnsureCaseRefundCapAsync(linked, refund.AmountVnd, refund.Id, ct);
        }

        var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == refund.OrderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        var otherActiveRefunds = await _db.RefundRecords
            .Where(r => r.OrderId == order.Id && r.Id != refund.Id && r.Status != RefundStatus.Rejected)
            .SumAsync(r => r.AmountVnd, ct);
        if (otherActiveRefunds + refund.AmountVnd > order.PaidAmountVnd)
        {
            throw new DomainException("REFUND_EXCEEDS_PAID_BALANCE",
                $"Approving refund ({refund.AmountVnd} VND) would exceed paid balance ({order.PaidAmountVnd} VND).");
        }

        refund.Status = RefundStatus.Approved;
        refund.ApprovedByUserId = sellerId;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToRefundDto(refund);
    }

    private async Task EnsureCaseRefundCapAsync(AfterSalesCase linked, long amount, Guid? exclude, CancellationToken ct)
    {
        long? cap = null;
        if (linked.Type == AfterSalesType.Return)
        {
            var item = await _db.OrderItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == linked.OrderItemId && i.OrderId == linked.OrderId, ct);
            if (item is null || item.Quantity <= 0 || linked.AffectedQty <= 0 || linked.AffectedQty > item.Quantity)
                throw new DomainException("REFUND_CASE_ITEM_REQUIRED", "A line-specific return requires a valid purchased quantity.", StatusCodes.Status409Conflict);
            cap = (long)((decimal)item.NetLineTotalVnd * linked.AffectedQty / item.Quantity);
        }
        else if (linked.Type == AfterSalesType.Exchange) cap = Math.Max(0, -linked.PriceDeltaVnd);
        if (!cap.HasValue) return;
        var already = await _db.RefundRecords.Where(r => r.AfterSalesCaseId == linked.Id && r.Id != exclude && r.Status != RefundStatus.Rejected).SumAsync(r => (long?)r.AmountVnd, ct) ?? 0;
        if (amount > Math.Max(0, cap.Value - already))
            throw new DomainException("REFUND_EXCEEDS_CASE_CREDIT", "Refund exceeds remaining net value of the approved return or exchange.", StatusCodes.Status409Conflict);
    }

    public async Task<RefundRecordDto> ConfirmManualRefundPayoutAsync(Guid refundId, string externalReference, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(externalReference))
        {
            throw new DomainException("EXTERNAL_REFERENCE_REQUIRED", "A non-blank bank payout reference is required.");
        }

        var refundRef = await _db.RefundRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == refundId, ct)
            ?? throw new KeyNotFoundException("Refund record not found.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042002);", ct);
        await AcquireOrderLockAsync(refundRef.OrderId, ct);

        var refund = await _db.RefundRecords.FirstOrDefaultAsync(r => r.Id == refundId, ct)
            ?? throw new KeyNotFoundException("Refund record not found.");
        if (refund.Status == RefundStatus.Executed && string.Equals(refund.ExternalReference, externalReference.Trim(), StringComparison.Ordinal))
            return ToRefundDto(refund);
        if (refund.Status is not (RefundStatus.Approved or RefundStatus.Unknown))
        {
            throw new DomainException("INVALID_REFUND_STATE", "Only approved or unknown-outcome refunds can be reconciled as executed with payout proof.");
        }

        if (await _db.RefundRecords.AnyAsync(r => r.Id != refund.Id && r.ExternalReference == externalReference.Trim(), ct))
            throw new DomainException("DUPLICATE_REFUND_PAYOUT_REFERENCE", "This payout evidence is already assigned to another refund.", StatusCodes.Status409Conflict);
        var nowUtc = DateTimeOffset.UtcNow;
        refund.Status = RefundStatus.Executed;
        refund.ExternalReference = externalReference.Trim();
        refund.ExecutedAtUtc = nowUtc;
        refund.LastFailureReason = null;

        var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == refund.OrderId, ct);
        if (order is not null)
        {
            order.RefundedAmountVnd += refund.AmountVnd;
            order.UpdatedAtUtc = nowUtc;
            await RecordCappedRefundSpendLedgerReversalAsync(order, refund, nowUtc, "Manual refund payout reversal", ct);
        }

        if (order is not null)
            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N30", refund.Id.ToString(),
                "RefundRecord", refund.Id.ToString(), $"/account/orders/{order.Id}", "Hoàn tiền đã thực hiện", "Refund executed", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToRefundDto(refund);
    }

    public async Task<RefundRecordDto> ReportRefundExecutionFailureAsync(Guid refundId, string sellerId, ReportRefundExecutionFailureRequest req, CancellationToken ct)
    {
        var reference = await _db.RefundRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Id == refundId, ct) ?? throw new KeyNotFoundException("Refund not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var r = await _db.RefundRecords.SingleAsync(x => x.Id == refundId, ct);
        var outcome = req.OutcomeUnknown ? RefundStatus.Unknown : RefundStatus.Failed;
        if (r.Status == outcome) return ToRefundDto(r);
        if (r.Status != RefundStatus.Approved) throw new DomainException("INVALID_REFUND_STATE", "Only a pending approved payout can be marked as failed or unknown.", StatusCodes.Status409Conflict);
        if (string.IsNullOrWhiteSpace(req.EvidenceReason)) throw new DomainException("PAYOUT_EVIDENCE_REQUIRED", "Verified evidence is required.");
        r.Status = outcome;
        r.LastFailureReason = req.EvidenceReason.Trim();
        _db.AuditEvents.Add(new AuditEvent { ActorUserId = sellerId, ActorRole = AppRoles.Seller, EntityType = "RefundRecord", EntityId = r.Id.ToString(), Action = "RefundExecutionException",
            DetailsJson = JsonSerializer.Serialize(new { Outcome = outcome.ToString(), r.ExecutionAttempt }) });
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N31", $"{r.Id}:{r.ExecutionAttempt}:{outcome}", "RefundRecord", r.Id.ToString(),
            $"/seller/orders/{r.OrderId}", "Hoàn tiền cần đối soát", "Refund execution requires reconciliation", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToRefundDto(r);
    }

    public async Task<RefundRecordDto> ResolveUnknownRefundAsync(Guid refundId, string sellerId, ResolveUnknownRefundRequest req, CancellationToken ct)
    {
        if (!req.VerifiedNotExecuted || string.IsNullOrWhiteSpace(req.EvidenceReason))
            throw new DomainException("REFUND_RECONCILIATION_REQUIRED", "Prove the payout did not execute, or confirm verified payout evidence.", StatusCodes.Status409Conflict);
        var reference = await _db.RefundRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Id == refundId, ct) ?? throw new KeyNotFoundException("Refund not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireOrderLockAsync(reference.OrderId, ct);
        var r = await _db.RefundRecords.SingleAsync(x => x.Id == refundId, ct);
        if (r.Status is not (RefundStatus.Unknown or RefundStatus.Failed))
            throw new DomainException("INVALID_REFUND_STATE", "Refund is not awaiting reconciliation.", StatusCodes.Status409Conflict);
        r.Status = RefundStatus.Approved;
        r.ExecutionAttempt++;
        r.LastFailureReason = null;
        _db.AuditEvents.Add(new AuditEvent { ActorUserId = sellerId, ActorRole = AppRoles.Seller, EntityType = "RefundRecord", EntityId = r.Id.ToString(), Action = "RefundRetryAuthorizedAfterReconciliation",
            DetailsJson = JsonSerializer.Serialize(new { r.ExecutionAttempt, Evidence = req.EvidenceReason.Trim() }) });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToRefundDto(r);
    }

    private async Task RecordCappedRefundSpendLedgerReversalAsync(Order order, RefundRecord refund, DateTimeOffset nowUtc, string reasonPrefix, CancellationToken ct)
    {
        if (order.Status != OrderStatus.Completed || refund.IdempotencyKey.StartsWith("exchange-rejected-paid-delta:", StringComparison.Ordinal)) return;
        var netGoodsVnd = Math.Max(0, order.SubtotalVnd - order.VoucherDiscountVnd);
        var alreadyReversed = await _db.SpendLedgerEntries
            .Where(e => e.OrderId == order.Id && e.SignedAmountVnd < 0)
            .SumAsync(e => -e.SignedAmountVnd, ct);
        var remainingReversible = Math.Max(0, netGoodsVnd - alreadyReversed);
        var reversalVnd = Math.Min(refund.AmountVnd, remainingReversible);
        var refundLedgerKey = $"refund:{refund.Id:N}";
        if (reversalVnd > 0 && !await _db.SpendLedgerEntries.AnyAsync(e => e.IdempotencyKey == refundLedgerKey, ct))
        {
            var (weekKey, monthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(nowUtc);
            _db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = order.CustomerId,
                OrderId = order.Id,
                SignedAmountVnd = -reversalVnd,
                PeriodWeekKey = weekKey,
                PeriodMonthKey = monthKey,
                Reason = $"{reasonPrefix} for order {order.OrderNumber}",
                IdempotencyKey = refundLedgerKey,
                OccurredAtUtc = nowUtc,
                RecordedAtUtc = DateTimeOffset.UtcNow
            });
        }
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
        if (s is null || !s.PaymentProviderVerified || !string.Equals(s.PaymentProviderMode, _paymentProvider.IsSimulated ? "LocalSimulation" : "SePay", StringComparison.OrdinalIgnoreCase) || (!_paymentProvider.IsSimulated && !_configuration.GetValue<bool>("LiveProviders:SePayIntegrationVerified")))
            missing.Add("VerifiedPaymentProvider");
        if (_shippingProvider is DisabledShippingAdapter || s is null || !s.ShippingProviderVerified || !string.Equals(s.ShippingProviderMode, _shippingProvider.IsSimulated ? "LocalSimulation" : "Ghn", StringComparison.OrdinalIgnoreCase) || (!_shippingProvider.IsSimulated && !_configuration.GetValue<bool>("LiveProviders:GhnIntegrationVerified")))
            missing.Add("VerifiedShippingProvider");

        if (missing.Count > 0)
        {
            throw new PrerequisiteMissingException(
                "Store is paused or missing pickup locality or verified provider configuration.",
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

    private sealed record CheckoutLineSource(ProductVariant Variant, int Quantity, LargeQuantityRequest? BulkAgreement = null)
    {
        public long UnitPriceVnd => BulkAgreement?.ProposedUnitPriceVnd ?? Variant.PriceVnd;
    }

    private async Task<(List<CheckoutLineSource> Lines, CustomDesignRequest? CustomReq, CustomQuote? Quote, List<CartItem> CartItemsToRemove)> LoadCheckoutSourcesAsync(
        string customerId, Guid? customRequestId, List<Guid>? selectedCartItemIds, BuyNowItemInput? buyNowItem, CancellationToken ct, Guid? bulkRequestId = null, int? expectedBulkVersion = null)
    {
        var lines = new List<CheckoutLineSource>();
        var cartItemsToRemove = new List<CartItem>();

        if (bulkRequestId.HasValue)
        {
            if (buyNowItem is not null || customRequestId.HasValue || selectedCartItemIds is { Count: > 0 })
                throw new DomainException("BULK_CHECKOUT_ISOLATED", "An accepted bulk proposal must be checked out independently.");
            var bulk = await _db.LargeQuantityRequests.SingleOrDefaultAsync(r => r.Id == bulkRequestId && r.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Bulk request not found.");
            if (bulk.Status != "Accepted" || bulk.ConvertedOrderId.HasValue || expectedBulkVersion != bulk.ProposalVersion)
                throw new DomainException("BULK_AGREEMENT_UNAVAILABLE", "Bulk proposal must be accepted at the exact current version and not already converted.", StatusCodes.Status409Conflict);
            var agreement = await _db.LargeQuantityProposals.SingleOrDefaultAsync(p => p.RequestId == bulk.Id && p.Version == bulk.ProposalVersion && p.Status == "Accepted", ct);
            if (agreement is null || agreement.Quantity != bulk.RequestedQty || agreement.UnitPriceVnd != bulk.ProposedUnitPriceVnd || agreement.DepositVnd != bulk.ProposedDepositVnd)
                throw new DomainException("BULK_AGREEMENT_UNAVAILABLE", "Accepted bulk proposal is missing or inconsistent.", StatusCodes.Status409Conflict);
            var variant = await _db.ProductVariants.Include(v => v.Product).Include(v => v.PackingProfile)
                .SingleOrDefaultAsync(v => v.Id == bulk.VariantId && v.IsActive && v.Product.IsPublished && !v.Product.IsDiscontinued, ct)
                ?? throw new DomainException("VARIANT_UNAVAILABLE", "The negotiated variant is no longer available.", StatusCodes.Status409Conflict);
            var supply = variant.AvailableQty + (variant.AllowBackorder ? Math.Max(0, variant.BackorderCapacityLimit - variant.BackorderUsedQty) : 0);
            if (supply < agreement.Quantity) throw new DomainException("INSUFFICIENT_CAPACITY", "The accepted quantity exceeds current available capacity; Seller must update capacity or issue a new proposal.", StatusCodes.Status409Conflict);
            lines.Add(new CheckoutLineSource(variant, agreement.Quantity, bulk));
            return (lines, null, null, cartItemsToRemove);
        }

        if (buyNowItem is not null)
        {
            // Isolated Buy-Now: does NOT read or clear customer's cart!
            var variant = await _db.ProductVariants
                .Include(v => v.Product).Include(v => v.PackingProfile)
                .FirstOrDefaultAsync(v => v.Id == buyNowItem.VariantId && v.IsActive, ct)
                ?? throw new KeyNotFoundException("Product variant not found.");
            if (!variant.Product.IsPublished || variant.Product.IsDiscontinued)
                throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "This product is not available for purchase.");
            if (variant.Product.Kind == ProductKind.CustomTemplate)
                throw new DomainException("CUSTOM_REQUIRES_QUOTE", "Custom items require a quote before checkout.");
            lines.Add(new CheckoutLineSource(variant, buyNowItem.Quantity));
        }
        else
        {
            var cart = await _db.Carts
                .Include(c => c.Items).ThenInclude(i => i.Variant).ThenInclude(v => v.Product)
                .Include(c => c.Items).ThenInclude(i => i.Variant).ThenInclude(v => v.PackingProfile)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);

            var requested = selectedCartItemIds?.Distinct().ToArray();
            // Null preserves legacy whole-cart checkout. An explicitly empty selection means NO catalog cart lines.
            var chosen = cart?.Items.Where(i => requested is null || requested.Contains(i.Id)).ToList() ?? [];
            if (requested is { Length: > 0 } && chosen.Count != requested.Length)
                throw new DomainException("SELECTED_CART_ITEMS_NOT_FOUND", "A selected cart item is missing or is not in your cart. Refresh and select again.", StatusCodes.Status409Conflict);

            foreach (var ci in chosen)
            {
                if (!ci.Variant.IsActive || !ci.Variant.Product.IsPublished || ci.Variant.Product.IsDiscontinued ||
                    ci.Variant.Product.Kind == ProductKind.CustomTemplate || ci.Quantity <= 0)
                    throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "A selected cart item is no longer available. Refresh your cart.", StatusCodes.Status409Conflict);
                lines.Add(new CheckoutLineSource(ci.Variant, ci.Quantity));
                cartItemsToRemove.Add(ci);
            }
        }

        CustomDesignRequest? customReq = null;
        CustomQuote? customQuote = null;
        if (customRequestId.HasValue)
        {
            customReq = await _db.CustomDesignRequests.Include(r => r.Quotes).Include(r => r.Revisions)
                .FirstOrDefaultAsync(r => r.Id == customRequestId.Value && r.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Custom design request not found.");
            if (customReq.ConvertedOrderId.HasValue)
            {
                throw new DomainException("CUSTOM_QUOTE_ALREADY_CONVERTED", "This custom design request has already been converted to an order.", StatusCodes.Status409Conflict);
            }
            customQuote = customReq.Quotes.OrderByDescending(q => q.VersionNumber).FirstOrDefault();
            var currentDesign = customReq.Revisions.OrderByDescending(r => r.VersionNumber).FirstOrDefault();
            if (customReq.Status != CustomRequestStatus.QuoteAccepted || customQuote is null ||
                !customQuote.IsAcceptedByCustomer || !customQuote.AcceptedAtUtc.HasValue ||
                customQuote.ChangesRequestedAtUtc.HasValue ||
                currentDesign is null || !currentDesign.IsApprovedByCustomer || currentDesign.ChangesRequestedAtUtc.HasValue ||
                currentDesign.Id != customQuote.ApprovedDesignRevisionId)
                throw new DomainException("CUSTOM_QUOTE_NOT_ACCEPTED", "Checkout requires the current accepted quote and its exact approved design revision.", StatusCodes.Status409Conflict);
        }

        if (lines.Count == 0 && customQuote is null)
        {
            throw new DomainException("EMPTY_CHECKOUT", "Cart is empty and no buy-now item or accepted custom quote was specified.");
        }

        return (lines, customReq, customQuote, cartItemsToRemove);
    }

    private static List<string> CollectRequestedVoucherCodes(string? singleCode, List<string>? codes)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(singleCode)) list.Add(singleCode.Trim().ToUpperInvariant());
        if (codes is not null)
        {
            foreach (var c in codes)
            {
                if (!string.IsNullOrWhiteSpace(c)) list.Add(c.Trim().ToUpperInvariant());
            }
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<(List<Voucher> Vouchers, long GoodsDiscountVnd, long ShippingDiscountVnd)> ValidateVoucherSetAsync(
        string customerId, List<string> codes, long catalogSubtotalVnd, long customSubtotalVnd, long shippingFeeVnd, CancellationToken ct)
    {
        if (codes.Count == 0) return (new List<Voucher>(), 0, 0);

        var loaded = new List<Voucher>();
        var seenGroups = new HashSet<VoucherGroup>();
        var now = DateTimeOffset.UtcNow;

        foreach (var normalized in codes)
        {
            var v = await _db.Vouchers.FirstOrDefaultAsync(x => x.Code == normalized && x.IsActive, ct)
                ?? throw new DomainException("INVALID_VOUCHER", $"Voucher '{normalized}' is invalid or inactive.");

            if (v.Group == VoucherGroup.Shipping && shippingFeeVnd <= 0)
                throw new DomainException("SHIPPING_NOT_CONFIRMED", "A shipping voucher requires a confirmed shipping charge; estimate-only fees do not consume voucher rights.");
            if (v.IsPrivate && !string.Equals(v.AssignedCustomerId, customerId, StringComparison.Ordinal))
                throw new DomainException("VOUCHER_PRIVATE_FORBIDDEN", $"Voucher '{normalized}' is private and not assigned to your account.", StatusCodes.Status403Forbidden);

            if (now < v.StartsAtUtc || now > v.ExpiresAtUtc || v.UsedCount >= v.UsageLimit)
                throw new DomainException("VOUCHER_UNAVAILABLE", $"Voucher '{normalized}' is expired or fully redeemed.");

            var custUsed = await _db.VoucherRedemptions.CountAsync(r => r.VoucherId == v.Id && r.CustomerId == customerId, ct);
            if (custUsed >= v.PerCustomerLimit)
                throw new DomainException("VOUCHER_CUSTOMER_LIMIT_REACHED", $"You have already reached the usage limit for voucher '{normalized}'.");

            var eligibleSubtotal = v.AllowCustomItems ? (catalogSubtotalVnd + customSubtotalVnd) : catalogSubtotalVnd;
            if (eligibleSubtotal <= 0 && v.Group != VoucherGroup.Shipping)
                throw new DomainException("VOUCHER_CUSTOM_NOT_ALLOWED", $"Voucher '{normalized}' cannot be applied to custom design items.");
            if (eligibleSubtotal < v.MinOrderSubtotalVnd)
                throw new DomainException("VOUCHER_MIN_SPEND", $"Minimum eligible subtotal of {v.MinOrderSubtotalVnd} VND required for '{normalized}'.");

            if (!string.IsNullOrWhiteSpace(v.RequiredTierCode))
            {
                var (customerRule, requiredRule) = await ResolveTierEligibilityAsync(customerId, v.RequiredTierCode, ct);
                if (requiredRule is null || customerRule is null || customerRule.DisplayOrder < requiredRule.DisplayOrder)
                    throw new DomainException("VOUCHER_TIER_REQUIRED", $"Voucher '{normalized}' requires membership tier '{v.RequiredTierCode}'.");
            }

            if (!seenGroups.Add(v.Group))
                throw new DomainException("VOUCHER_GROUP_CONFLICT", $"At most one voucher per group ({v.Group}) may be applied.");

            loaded.Add(v);
        }

        if (!AreVouchersMutuallyCompatible(loaded))
        {
            throw new DomainException("VOUCHER_INCOMPATIBLE", "Selected vouchers are mutually incompatible across voucher groups.");
        }

        var (goodsDisc, shipDisc) = ComputeVoucherSetDiscounts(loaded, catalogSubtotalVnd, customSubtotalVnd, shippingFeeVnd);
        return (loaded, goodsDisc, shipDisc);
    }

    private async Task<bool> IsVoucherIndividuallyEligibleAsync(string customerId, Voucher v, long catalogSubtotal, long customSubtotal, CancellationToken ct)
    {
        var eligibleSubtotal = v.AllowCustomItems ? (catalogSubtotal + customSubtotal) : catalogSubtotal;
        if (eligibleSubtotal <= 0 && v.Group != VoucherGroup.Shipping) return false;
        if (eligibleSubtotal < v.MinOrderSubtotalVnd) return false;
        var custUsed = await _db.VoucherRedemptions.CountAsync(r => r.VoucherId == v.Id && r.CustomerId == customerId, ct);
        if (custUsed >= v.PerCustomerLimit) return false;
        if (!string.IsNullOrWhiteSpace(v.RequiredTierCode))
        {
            var (customerRule, requiredRule) = await ResolveTierEligibilityAsync(customerId, v.RequiredTierCode, ct);
            if (requiredRule is null || customerRule is null || customerRule.DisplayOrder < requiredRule.DisplayOrder) return false;
        }
        return true;
    }

    private async Task<(MembershipTierRule? CustomerRule, MembershipTierRule? RequiredRule)> ResolveTierEligibilityAsync(
        string customerId, string requiredTierCode, CancellationToken ct)
    {
        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);
        var requiredRule = rules.FirstOrDefault(r => string.Equals(r.Code, requiredTierCode, StringComparison.OrdinalIgnoreCase));
        var (tierCode, _) = await LoyaltyLeaderboardService.ResolveFinalizedTierAsync(_db, customerId, DateTimeOffset.UtcNow, ct);
        var customerRule = rules.FirstOrDefault(r => string.Equals(r.Code, tierCode, StringComparison.OrdinalIgnoreCase));
        return (customerRule, requiredRule);
    }

    private static bool AreVouchersMutuallyCompatible(IReadOnlyList<Voucher> vouchers)
    {
        for (int i = 0; i < vouchers.Count; i++)
        {
            var aExcl = ParseGroupSet(vouchers[i].IncompatibleWithGroupsCsv);
            for (int j = i + 1; j < vouchers.Count; j++)
            {
                var bExcl = ParseGroupSet(vouchers[j].IncompatibleWithGroupsCsv);
                if (aExcl.Contains(vouchers[j].Group.ToString()) || bExcl.Contains(vouchers[i].Group.ToString()))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static HashSet<string> ParseGroupSet(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private sealed record CustomAgreementSnapshot(Guid RequestId, Guid QuoteId, int QuoteVersion, Guid? RevisionId, long ItemPriceVnd, long DepositRequiredVnd);
    private sealed record VoucherEntitlementSnapshot(Guid Id, string Code, string TermsFingerprint, long DiscountVnd);

    // Immutable entitlement proof stored with the order, independent of later Seller edits.
    private static string VoucherTermsFingerprint(Voucher v) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            v.Id, v.Code, v.Group, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd,
            v.UsageLimit, v.PerCustomerLimit, v.AllowCustomItems, v.IsPrivate, v.AssignedCustomerId,
            v.IncompatibleWithGroupsCsv, v.RequiredTierCode, v.IsActive, v.StartsAtUtc, v.ExpiresAtUtc
        }))));

    private static (long GoodsDiscountVnd, long ShippingDiscountVnd) ComputeVoucherSetDiscounts(
        IReadOnlyList<Voucher> vouchers, long catalogSubtotal, long customSubtotal, long shippingFee,
        Dictionary<Guid, long>? allocations = null)
    {
        long goodsDiscount = 0;
        long shippingDiscount = 0;
        long totalGoods = catalogSubtotal + customSubtotal;

        foreach (var v in vouchers.OrderBy(x => x.Group))
        {
            var before = v.Group == VoucherGroup.Shipping ? shippingDiscount : goodsDiscount;
            if (v.Group == VoucherGroup.Shipping)
            {
                long d = v.DiscountType == VoucherDiscountType.FixedVnd
                    ? v.DiscountValue
                    : (shippingFee * v.DiscountValue) / 100;
                if (v.MaxDiscountVnd.HasValue) d = Math.Min(d, v.MaxDiscountVnd.Value);
                shippingDiscount = Math.Min(shippingFee, shippingDiscount + d);
            }
            else
            {
                var baseAmt = v.AllowCustomItems ? totalGoods : catalogSubtotal;
                var remainingBase = Math.Max(0, baseAmt - goodsDiscount);
                long d = v.DiscountType == VoucherDiscountType.FixedVnd
                    ? v.DiscountValue
                    : (remainingBase * v.DiscountValue) / 100;
                if (v.MaxDiscountVnd.HasValue) d = Math.Min(d, v.MaxDiscountVnd.Value);
                goodsDiscount = Math.Min(totalGoods, goodsDiscount + Math.Min(d, remainingBase));
            }
            if (allocations is not null)
                allocations[v.Id] = (v.Group == VoucherGroup.Shipping ? shippingDiscount : goodsDiscount) - before;
        }
        return (goodsDiscount, shippingDiscount);
    }

    private static (long Confirmed, long Estimate) ShippingFeeComponents(long carrierQuote, bool split, CustomQuote? custom)
    {
        if (custom is null) return (carrierQuote * (split ? 2 : 1), 0);
        return (split ? carrierQuote : 0, custom.EstimatedShippingVnd);
    }

    private static bool HasMixedFulfillment(List<CheckoutLineSource> lines, CustomQuote? customQuote)
    {
        var hasStocked = lines.Any(i => i.Variant.AvailableQty > 0);
        var hasDelayed = customQuote is not null || lines.Any(i => i.Variant.AvailableQty < i.Quantity);
        return hasStocked && hasDelayed;
    }

    private static (long ImmediateOnlineVnd, long CodBalanceVnd) ComputePaymentSplit(
        StoreSettings s, List<CheckoutLineSource> lines, CustomQuote? customQuote, long goodsDiscountVnd, long totalVnd, bool preferCod)
    {
        // Use the same deterministic largest-remainder allocation as the persisted order.
        var parts = new List<(CheckoutLineSource Source, OrderItem Item, long Raw)>();
        foreach (var line in lines.OrderBy(l => l.Variant.Id))
        {
            var stocked = Math.Min(Math.Max(0, line.Variant.AvailableQty), line.Quantity);
            foreach (var (quantity, backorder) in new[] { (stocked, false), (line.Quantity-stocked, true) })
                if (quantity > 0) parts.Add((line, new OrderItem { Quantity = quantity, IsBackorder = backorder }, line.UnitPriceVnd * quantity));
        }
        var amounts = parts.Select(p => (p.Item, p.Raw)).ToList();
        OrderItem? customItem = customQuote is null ? null : new OrderItem { Quantity = 1, IsCustom = true };
        if (customItem is not null) amounts.Add((customItem, customQuote!.ItemPriceVnd));
        AllocateDiscountLargestRemainder(amounts, goodsDiscountVnd);
        long requiredDeposit = customQuote is null ? 0 : Math.Min(customQuote.DepositRequiredVnd, customItem!.NetLineTotalVnd);
        bool hasStocked = parts.Any(p => !p.Item.IsBackorder);
        bool hasBackorder = parts.Any(p => p.Item.IsBackorder);
        foreach (var group in parts.GroupBy(p => p.Source.Variant.Id))
        {
            var agreed = group.First().Source.BulkAgreement;
            if (agreed is not null) { requiredDeposit += Math.Min(agreed.ProposedDepositVnd ?? 0, group.Sum(p => p.Item.NetLineTotalVnd)); continue; }
            foreach (var part in group)
            {
                var v = part.Source.Variant; var item = part.Item;
                var mode = v.DepositModeOverride ?? (item.IsBackorder ? s.MadeToOrderDepositMode : s.CatalogDepositMode);
                var fixedVnd = v.DepositModeOverride.HasValue ? v.DepositFixedVndOverride ?? 0 : (item.IsBackorder ? s.MadeToOrderDepositFixedVnd : s.DefaultCatalogDepositFixedVnd);
                var pct = v.DepositModeOverride.HasValue ? v.DepositPercentOverride ?? 0 : (item.IsBackorder ? s.MadeToOrderDepositPercent : s.DefaultCatalogDepositPercent);
                requiredDeposit += mode == DepositCalculationMode.FixedPerUnit ? Math.Min(fixedVnd * item.Quantity, item.NetLineTotalVnd) : item.NetLineTotalVnd * pct / 100;
            }
        }

        requiredDeposit = Math.Min(requiredDeposit, totalVnd);

        // Full online payment of confirmed total is ALWAYS available when preferCod == false
        var codAllowedByType = s.CodEnabled
            && (!hasStocked || s.CodAllowedForStocked)
            && (!hasBackorder || s.CodAllowedForMadeToOrder)
            && (customQuote is null || s.CodAllowedForCustom);

        if (!preferCod || !codAllowedByType)
        {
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

    internal async Task<Order> LoadOrderFullAsync(Guid orderId, CancellationToken ct) =>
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
            i.Quantity, i.Variant.PriceVnd, i.Variant.PriceVnd * i.Quantity,
            CartRules.IsVisibleCatalogVariant(i.Variant) ? i.Variant.ComputeAvailability() : ProductAvailabilityStatus.Unavailable,
            CartRules.IsVisibleCatalogVariant(i.Variant) ? Math.Min(100, i.Variant.AvailableQty + (i.Variant.AllowBackorder ? Math.Max(0, i.Variant.BackorderCapacityLimit - i.Variant.BackorderUsedQty) : 0)) : 0)).ToList();
        var mixed = items.Select(x => x.AvailabilityStatus).Distinct().Count() > 1;
        return new CartDto(cart.Id, items, items.Sum(x => x.LineSubtotalVnd), mixed);
    }

    private static PaymentObligationDto ToObligationDto(PaymentObligation o) =>
        new(o.Id, o.Type, o.Status, o.RevisionNumber, o.AmountVnd, o.PaidAmountVnd, o.IsEstimateOnly, o.PaymentReference, o.QrCodePayload, o.ExpiresAtUtc);

    private static ShipmentDto ToShipmentDto(Shipment s, bool includeSellerCosts = true) =>
        new(s.Id, s.ShipmentGroupLabel, s.CarrierMode, s.CarrierName, s.TrackingCode, s.Status,
            s.AgreedCustomerFeeVnd, includeSellerCosts ? s.ActualCarrierFeeVnd : null, includeSellerCosts ? s.SellerVarianceVnd : null, s.CodExpectedVnd,
            s.CodStatus, s.CustomerConfirmedReceipt, s.DispatchedAtUtc, s.DeliveredAtUtc);

    private static OrderDetailDto ToOrderDto(Order o, bool includeSellerCosts = false) =>
        new(o.Id, o.OrderNumber, o.CustomerId, o.Status, o.DeliveryMode, o.HasCustomItems, o.HasBackorderItems,
            o.RecipientName, o.RecipientPhone,
            $"{o.StreetLineSnapshot}, {o.WardNameSnapshot}, {o.ProvinceNameSnapshot}",
            o.SubtotalVnd, o.VoucherDiscountVnd, o.AppliedVoucherCode, o.AgreedShippingFeeVnd,
            o.TotalAmountVnd, o.PaidAmountVnd, o.RefundedAmountVnd,
            Math.Max(0, o.TotalAmountVnd - o.PaidAmountVnd),
            o.CreatedAtUtc,
            o.Items.Select(i => new OrderItemDto(i.Id, i.VariantId, i.CustomRequestId, i.SkuSnapshot, i.ProductNameSnapshot, i.IsBackorder, i.IsCustom, i.Quantity, i.UnitPriceVnd, i.AllocatedDiscountVnd, i.NetLineTotalVnd)).ToList(),
            o.Obligations.OrderBy(ob => ob.CreatedAtUtc).Select(ToObligationDto).ToList(),
            o.Shipments.OrderBy(s => s.CreatedAtUtc).Select(s => ToShipmentDto(s, includeSellerCosts)).ToList(), o.LargeQuantityRequestId, o.LargeQuantityProposalVersion, o.AgreedBulkLeadTimeDays,
            o.Obligations.Where(ob => ob.Type == ObligationType.PendingEstimateShipping && ob.Status == ObligationStatus.AwaitingCustomerApproval).Select(ob => (long?)ob.AmountVnd).FirstOrDefault());

    private static AfterSalesCaseDto ToCaseDto(AfterSalesCase c) =>
        new(c.Id, c.OrderId, c.OpenedByUserId, c.Type, c.Status, c.Reason, c.InspectionPassed, c.StockRestored, c.ResolutionNotes, c.CreatedAtUtc, c.OrderItemId, c.AffectedQty, c.ProposedNewDeadline, c.CustomerAcceptedDelay);

    // PostgreSQL timestamptz stores microsecond precision, while .NET may generate
    // 100-nanosecond ticks (notably on Linux). Return the persisted precision even
    // on the initial response, so exact idempotent retries have identical timestamps.
    private static DateTimeOffset RefundTimestamp(DateTimeOffset value) =>
        new(value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    private static RefundRecordDto ToRefundDto(RefundRecord r) =>
        new(r.Id, r.OrderId, r.AfterSalesCaseId, r.IdempotencyKey, r.AmountVnd, r.Status, r.ExecutionMode, r.ExternalReference,
            RefundTimestamp(r.CreatedAtUtc), r.ExecutedAtUtc is { } executed ? RefundTimestamp(executed) : null,
            r.ExecutionAttempt, r.LastFailureReason);
}
