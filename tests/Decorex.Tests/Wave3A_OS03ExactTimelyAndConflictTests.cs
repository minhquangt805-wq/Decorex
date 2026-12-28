using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave3A_OS03ExactTimelyAndConflictTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Wave3A_OS03ExactTimelyAndConflictTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(string email)
    {
        var c = _factory.CreateClient();
        var r = await c.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword));
        r.EnsureSuccessStatusCode();
        var auth = (await r.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts))!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (c, auth);
    }

    private async Task<HttpResponseMessage> SendSePayWebhookAsync(SePayWebhookPayload payload)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        req.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        req.Content = JsonContent.Create(payload);
        return await _guest.SendAsync(req);
    }

    private async Task<(OrderDetailDto Order, PaymentObligationDto Obligation, DateTimeOffset DeadlineUtc)> CreateAndExpireOrderAsync(
        HttpClient customer, Guid addressId, Guid variantId, List<string>? voucherCodes = null)
    {
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addressId, PreferCodForRemainingBalance: false,
                BuyNowItem: new BuyNowItemInput(variantId, 1), VoucherCodes: voucherCodes)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(OrderStatus.PendingPayment, order!.Status);
        var ob = order.Obligations.First(o => o.Status == ObligationStatus.Pending);

        var deadlineUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var resList = await db.StockReservations.Where(r => r.OrderId == order.Id).ToListAsync();
            foreach (var r in resList) r.ExpiresAtUtc = deadlineUtc;
            var dbObligation = await db.PaymentObligations.FindAsync(ob.Id);
            dbObligation!.CreatedAtUtc = deadlineUtc.AddMinutes(-15);
            dbObligation.ExpiresAtUtc = deadlineUtc;
            await db.SaveChangesAsync();

            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.ReleaseExpiredReservationsAsync(CancellationToken.None);
        }

        var afterExp = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Cancelled, afterExp!.Status);
        return (afterExp, ob, deadlineUtc);
    }

    [Fact]
    public async Task Wave3A_OS03_EnforcesExactAmount_And_TimelyTransferTimestamp_FailClosed()
    {
        var (customer1, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variantId = prod!.Variants[0].Id;

        // 1. Missing/ambiguous timestamp -> MUST FAIL CLOSED (do NOT auto-revive even if exact amount & stock free!)
        var (ordNoTs, obNoTs, _) = await CreateAndExpireOrderAsync(customer1, addrs![0].Id, variantId);
        var resNoTs = await (await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"W3A-NOTS-{Guid.NewGuid():N}", "in", obNoTs.AmountVnd, obNoTs.PaymentReference, "LocalSimulation", "000", TransactionDate: null)))
            .Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentPreservedForActionCenter", resNoTs!.Status);
        Assert.Equal(OrderStatus.Cancelled, (await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{ordNoTs.Id}", JsonOpts))!.Status);

        // 2. Transfer AT exact deadline (== expiresAtUtc, half-open) -> MUST NOT auto-revive!
        var (ordAtDead, obAtDead, deadAt) = await CreateAndExpireOrderAsync(customer1, addrs[0].Id, variantId);
        var resAtDead = await (await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"W3A-AT-{Guid.NewGuid():N}", "in", obAtDead.AmountVnd, obAtDead.PaymentReference, "LocalSimulation", "000",
            TransactionDate: deadAt.ToString("O"))))
            .Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentPreservedForActionCenter", resAtDead!.Status);
        Assert.Equal(OrderStatus.Cancelled, (await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{ordAtDead.Id}", JsonOpts))!.Status);

        // 3. Transfer AFTER deadline (> expiresAtUtc) -> MUST NOT auto-revive!
        var (ordAfter, obAfter, deadAfter) = await CreateAndExpireOrderAsync(customer1, addrs[0].Id, variantId);
        var resAfter = await (await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"W3A-AFTER-{Guid.NewGuid():N}", "in", obAfter.AmountVnd, obAfter.PaymentReference, "LocalSimulation", "000",
            TransactionDate: deadAfter.AddSeconds(10).ToString("O"))))
            .Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentPreservedForActionCenter", resAfter!.Status);
        Assert.Equal(OrderStatus.Cancelled, (await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{ordAfter.Id}", JsonOpts))!.Status);

        // 4. Timely (< deadline) BUT Overpayment (+10,000 VND) -> MUST NOT auto-revive!
        var (ordOver, obOver, deadOver) = await CreateAndExpireOrderAsync(customer1, addrs[0].Id, variantId);
        var resOver = await (await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"W3A-OVER-{Guid.NewGuid():N}", "in", obOver.AmountVnd + 10_000, obOver.PaymentReference, "LocalSimulation", "000",
            TransactionDate: deadOver.AddSeconds(-30).ToString("O"))))
            .Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentPreservedForActionCenter", resOver!.Status);
        Assert.Equal(OrderStatus.Cancelled, (await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{ordOver.Id}", JsonOpts))!.Status);

        // 5. Timely (< deadline) AND EXACT amount AND stock available -> auto-revives ONCE!
        var (ordExact, obExact, deadExact) = await CreateAndExpireOrderAsync(customer1, addrs[0].Id, variantId);
        var vnTimelyStr = deadExact.AddSeconds(-30).ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd HH:mm:ss");
        var resExact = await (await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"W3A-EXACT-{Guid.NewGuid():N}", "in", obExact.AmountVnd, obExact.PaymentReference, "LocalSimulation", "000",
            TransactionDate: vnTimelyStr)))
            .Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentReacquiredAndConfirmed", resExact!.Status);
        Assert.Equal(obExact.AmountVnd, resExact.AllocatedAmountVnd);
        var revivedOrder = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{ordExact.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, revivedOrder!.Status);
        Assert.Equal(obExact.AmountVnd, revivedOrder.PaidAmountVnd);
    }

    [Fact]
    public async Task OS03_OriginalVoucherTermsAndExactPerVoucherDiscountMustSurviveReacquisition()
    {
        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var product = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = product!.Variants[0].Id;
        var productCode = "EXACT-PRODUCT";
        var accountCode = "EXACT-ACCOUNT";
        foreach (var (code, group, discount) in new[] { (productCode, VoucherGroup.ProductPromotion, 20_000L), (accountCode, VoucherGroup.AccountBenefit, 10_000L) })
            (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(code, code, code,
                VoucherDiscountType.FixedVnd, discount, null, 0, 10, null,
                DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(5), Group: group, PerCustomerLimit: 10))).EnsureSuccessStatusCode();

        var codes = new List<string> { productCode, accountCode };
        var (unchanged, originalOb, originalDeadline) = await CreateAndExpireOrderAsync(customer, addresses![0].Id, variant, codes);
        var originalEvent = await SendSePayWebhookAsync(new SePayWebhookPayload(
            $"ORIGINAL-TERMS-{Guid.NewGuid():N}", "in", originalOb.AmountVnd, originalOb.PaymentReference, "LocalSimulation", "000",
            originalDeadline.AddSeconds(-60).ToString("O")));
        originalEvent.EnsureSuccessStatusCode();
        Assert.Equal("LatePaymentReacquiredAndConfirmed", (await originalEvent.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts))!.Status);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var discounts = await db.VoucherRedemptions.Where(r => r.OrderId == unchanged.Id).OrderBy(r => r.DiscountAppliedVnd).Select(r => r.DiscountAppliedVnd).ToListAsync();
            Assert.Equal(new long[] { 10_000, 20_000 }, discounts);
            Assert.Equal(unchanged.VoucherDiscountVnd, discounts.Sum());
        }

        var (edited, editedOb, editedDeadline) = await CreateAndExpireOrderAsync(customer, addresses[0].Id, variant, codes);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var voucher = await db.Vouchers.SingleAsync(v => v.Code == productCode);
            voucher.DiscountValue = 1_000; // Same code/id, materially changed benefit.
            await db.SaveChangesAsync();
        }
        var editedEventId = $"EDITED-TERMS-{Guid.NewGuid():N}";
        var editedEvent = await SendSePayWebhookAsync(new SePayWebhookPayload(
            editedEventId, "in", editedOb.AmountVnd, editedOb.PaymentReference, "LocalSimulation", "000",
            editedDeadline.AddSeconds(-60).ToString("O")));
        editedEvent.EnsureSuccessStatusCode();
        Assert.Equal("LatePaymentPreservedForActionCenter", (await editedEvent.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts))!.Status);
        using var verify = _factory.Services.CreateScope();
        var ctx = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(OrderStatus.Cancelled, (await ctx.Orders.SingleAsync(o => o.Id == edited.Id)).Status);
        Assert.False(await ctx.VoucherRedemptions.AnyAsync(r => r.OrderId == edited.Id));
        Assert.Equal(editedOb.AmountVnd, (await ctx.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == editedEventId)).AmountVnd);
        Assert.False(await ctx.PaymentAllocations.AnyAsync(a => a.PaymentObligationId == editedOb.Id));
    }

    [Fact]
    public async Task OS03_CustomAgreementReacquiresExactOriginalOrPreservesFundsAfterNewConversion()
    {
        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var address = addresses![0].Id;
        async Task<(Guid CustomId, OrderDetailDto Order, PaymentObligationDto Deposit, DateTimeOffset Deadline)> CreateExpire()
        {
            var request = await (await customer.PostAsJsonAsync("/api/v1/custom-requests",
                new CreateCustomRequestDto("Custom timely transfer", "Synthetic request", 650_000, null))).Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
            var revision = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{request!.Id}/revisions",
                new ProposeDesignRevisionRequest("Synthetic approved design", null))).Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
            (await customer.PostAsync($"/api/v1/custom-requests/{request.Id}/revisions/{revision!.Id}/approve", null)).EnsureSuccessStatusCode();
            var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{request.Id}/quotes",
                new CreateCustomQuoteRequest(650_000, 30_000, 300_000, 7, 5))).Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
            (await customer.PostAsync($"/api/v1/custom-requests/{request.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();
            var create = await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address, AcceptedCustomRequestId: request.Id));
            create.EnsureSuccessStatusCode();
            var order = (await create.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts))!;
            var deposit = order.Obligations.Single(o => o.Type == ObligationType.MadeToOrderDeposit);
            var deadline = DateTimeOffset.UtcNow.AddMinutes(-5);
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOb = await db.PaymentObligations.SingleAsync(o => o.Id == deposit.Id);
            dbOb.CreatedAtUtc = deadline.AddMinutes(-15);
            dbOb.ExpiresAtUtc = deadline;
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().ReleaseExpiredReservationsAsync(CancellationToken.None);
            Assert.Null((await db.CustomDesignRequests.SingleAsync(r => r.Id == request.Id)).ConvertedOrderId);
            return (request.Id, order, deposit, deadline);
        }

        var first = await CreateExpire();
        var response = await SendSePayWebhookAsync(new SePayWebhookPayload($"CUSTOM-OLD-{Guid.NewGuid():N}", "in",
            first.Deposit.AmountVnd, first.Deposit.PaymentReference, "LocalSimulation", "000", first.Deadline.AddSeconds(-60).ToString("O")));
        response.EnsureSuccessStatusCode();
        Assert.Equal("LatePaymentReacquiredAndConfirmed", (await response.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts))!.Status);
        var requestAfter = await customer.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{first.CustomId}", JsonOpts);
        Assert.Equal(first.Order.Id, requestAfter!.ConvertedOrderId);
        Assert.Equal(CustomRequestStatus.ConvertedToOrder, requestAfter.Status);

        var second = await CreateExpire();
        var secondConversion = await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address, AcceptedCustomRequestId: second.CustomId));
        secondConversion.EnsureSuccessStatusCode();
        var newOrder = (await secondConversion.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts))!;
        var oldEventId = $"CUSTOM-RECONVERTED-{Guid.NewGuid():N}";
        var oldTransfer = await SendSePayWebhookAsync(new SePayWebhookPayload(oldEventId, "in", second.Deposit.AmountVnd,
            second.Deposit.PaymentReference, "LocalSimulation", "000", second.Deadline.AddSeconds(-60).ToString("O")));
        oldTransfer.EnsureSuccessStatusCode();
        Assert.Equal("LatePaymentPreservedForActionCenter", (await oldTransfer.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts))!.Status);
        using var verify = _factory.Services.CreateScope();
        var ctx = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(newOrder.Id, (await ctx.CustomDesignRequests.SingleAsync(c => c.Id == second.CustomId)).ConvertedOrderId);
        Assert.Equal(OrderStatus.Cancelled, (await ctx.Orders.SingleAsync(o => o.Id == second.Order.Id)).Status);
        Assert.Equal(PaymentTransactionStatus.Unmatched, (await ctx.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == oldEventId)).Status);
    }

    [Fact]
    public async Task Wave3A_SameProviderTransactionId_WithConflictingPayload_IsQuarantinedNotSilentlyIgnored()
    {
        var txId = $"W3A-CONFLICT-{Guid.NewGuid():N}";
        var first = await SendSePayWebhookAsync(new SePayWebhookPayload(
            txId, "in", 150_000, "UNMATCHED-W3A-REF-1", "LocalSimulation", "000", DateTimeOffset.UtcNow.ToString("O")));
        first.EnsureSuccessStatusCode();

        // Exact replay -> DuplicateIgnored (200)
        var exactReplay = await SendSePayWebhookAsync(new SePayWebhookPayload(
            txId, "in", 150_000, "UNMATCHED-W3A-REF-1", "LocalSimulation", "000", DateTimeOffset.UtcNow.ToString("O")));
        exactReplay.EnsureSuccessStatusCode();
        var dupRes = await exactReplay.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.True(dupRes!.DuplicateIgnored);

        // Contradictory amount on SAME economic transaction ID -> 409 CONFLICTING_TRANSACTION_PAYLOAD + quarantined audit!
        var conflictResp = await SendSePayWebhookAsync(new SePayWebhookPayload(
            txId, "in", 999_000, "UNMATCHED-W3A-REF-1", "LocalSimulation", "000", DateTimeOffset.UtcNow.ToString("O")));
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
        Assert.Contains("CONFLICTING_TRANSACTION_PAYLOAD", await conflictResp.Content.ReadAsStringAsync());

        // Original verified receipt amount MUST remain untouched (150,000 VND) and quarantine audit logged!
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var txRow = await db.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == txId);
        Assert.Equal(150_000, txRow.AmountVnd);
        Assert.True(await db.AuditEvents.AnyAsync(a => a.Action == "ConflictingProviderTransaction" && a.EntityId == txId));
        // Same amount but a different economic reference is not an exact retry either.
        var referenceConflict = await SendSePayWebhookAsync(new SePayWebhookPayload(
            txId, "in", 150_000, "DIFFERENT-REFERENCE", "LocalSimulation", "000", DateTimeOffset.UtcNow.ToString("O")));
        Assert.Equal(HttpStatusCode.Conflict, referenceConflict.StatusCode);
        var receiptCount = await db.PaymentTransactions.CountAsync(t => t.ProviderTransactionId == txId);
        Assert.Equal(1, receiptCount);
    }

    [Fact]
    public async Task PaymentReference_ExactAdjustmentDoesNotCreditEmbeddedBaseReference()
    {
        var (customer, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var original = order!.Obligations.First(o => o.Status == ObligationStatus.Pending && !o.IsEstimateOnly);
        var adjustment = new Decorex.Api.Domain.Entities.PaymentObligation { OrderId = order.Id,
            Type = ObligationType.ShippingAdjustment, Status = ObligationStatus.Pending, AmountVnd = 10_000,
            PaymentReference = $"ADJ{original.PaymentReference}R2" };
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PaymentObligations.Add(adjustment);
            await db.SaveChangesAsync();
        }

        var id = $"REF-EXACT-{Guid.NewGuid():N}";
        var response = await SendSePayWebhookAsync(new SePayWebhookPayload(id, "in", adjustment.AmountVnd,
            $"CK ({adjustment.PaymentReference.ToLowerInvariant()})", "LocalSimulation", "000"));
        response.EnsureSuccessStatusCode();
        using var verify = _factory.Services.CreateScope();
        var ctx = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0L, (await ctx.PaymentObligations.SingleAsync(o => o.Id == original.Id)).PaidAmountVnd);
        Assert.Equal(adjustment.AmountVnd, (await ctx.PaymentObligations.SingleAsync(o => o.Id == adjustment.Id)).PaidAmountVnd);
        var payment = await ctx.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == id);
        Assert.Equal(adjustment.PaymentReference, payment.PaymentReference);
        Assert.Equal(adjustment.Id, (await ctx.PaymentAllocations.SingleAsync(a => a.PaymentTransactionId == payment.Id)).PaymentObligationId);
    }

    [Fact]
    public async Task PaymentReference_ActiveAndExpiredTokensRemainUnmatched_AndNotifySellerOnce()
    {
        var (customer, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants[0].Id;
        var (expiredOrder, expired, deadline) = await CreateAndExpireOrderAsync(customer, addrs![0].Id, variant);
        var activeOrder = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs[0].Id, BuyNowItem: new BuyNowItemInput(variant, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var active = activeOrder!.Obligations.First(o => o.Status == ObligationStatus.Pending && !o.IsEstimateOnly);
        var id = $"REF-AMBIG-{Guid.NewGuid():N}";
        var payload = new SePayWebhookPayload(id, "in", expired.AmountVnd,
            $"CK {active.PaymentReference} / {expired.PaymentReference}", "LocalSimulation", "000", deadline.AddSeconds(-1).ToString("O"));
        var response = await SendSePayWebhookAsync(payload);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("PreservedAsUnmatched", result!.Status);
        Assert.Null(result.MatchedOrderId);
        (await SendSePayWebhookAsync(payload)).EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tx = await db.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == id);
        Assert.Equal(PaymentTransactionStatus.Unmatched, tx.Status);
        Assert.Null(tx.OrderId);
        Assert.Equal(expired.AmountVnd, tx.AmountVnd);
        Assert.False(await db.PaymentAllocations.AnyAsync(a => a.PaymentTransactionId == tx.Id));
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.SingleAsync(o => o.Id == expiredOrder.Id)).Status);
        Assert.Equal(0L, (await db.Orders.SingleAsync(o => o.Id == activeOrder.Id)).PaidAmountVnd);
        Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N14" && n.ResourceId == id && n.RequiredRole == "Seller"));
    }
}
