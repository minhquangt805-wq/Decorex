using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave1C_ExchangeAndCancellationInventoryTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Wave1C_ExchangeAndCancellationInventoryTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginAsAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Wave1C_Exchange_ReservesReplacementAtAcceptance_RestocksOriginal_DeductsReplacement_And_CapsCumulativeQty()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var vSmall = prod!.Variants.First(v => v.Sku == "SUN-03"); // 280k
        var vLarge = prod.Variants.First(v => v.Sku == "SUN-05"); // 420k

        // Order 2 units of SUN-03, dispatch, deliver
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(vSmall.Id, 2))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var shipId = order!.Shipments[0].Id;
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{shipId}/delivered", null)).EnsureSuccessStatusCode();

        int smallOnHandBefore, largeOnHandBefore, largeReservedBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            smallOnHandBefore = (await db.ProductVariants.FindAsync(vSmall.Id))!.OnHandQty;
            var lg = (await db.ProductVariants.FindAsync(vLarge.Id))!;
            largeOnHandBefore = lg.OnHandQty;
            largeReservedBefore = lg.ReservedQty;
        }

        // Open Exchange #1 for qty 1 of 2
        var exch1 = await (await customer.PostAsJsonAsync("/api/v1/after-sales/exchanges",
            new OpenExchangeCaseRequest(order.Id, order.Items[0].Id, 1, FeeResponsibility.CustomerVoluntary, "Swap 1 unit")))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);

        // Attempt Exchange #2 for qty 2 on SAME OrderItem (1 + 2 = 3 > 2!) -> MUST fail 409 EXCEEDS_REMAINING_ITEM_QTY!
        var overQtyResp = await customer.PostAsJsonAsync("/api/v1/after-sales/exchanges",
            new OpenExchangeCaseRequest(order.Id, order.Items[0].Id, 2, FeeResponsibility.CustomerVoluntary, "Too many"));
        Assert.Equal(HttpStatusCode.Conflict, overQtyResp.StatusCode);
        Assert.Contains("EXCEEDS_REMAINING_ITEM_QTY", await overQtyResp.Content.ReadAsStringAsync());

        // Propose & Accept Exchange #1 -> MUST atomically reserve 1 unit of SUN-05 at acceptance!
        (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch1!.Id}/exchange/propose",
            new ProposeExchangeQuoteRequest(vLarge.Id, 0, FeeResponsibility.CustomerVoluntary, "Exact diff"))).EnsureSuccessStatusCode();
        var accepted = await (await customer.PostAsJsonAsync($"/api/v1/after-sales/{exch1.Id}/exchange/respond",
            new RespondExchangeQuoteRequest(true, 1))).Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lg = (await db.ProductVariants.FindAsync(vLarge.Id))!;
            Assert.Equal(largeReservedBefore + 1, lg.ReservedQty); // Reserved atomically at acceptance!
            Assert.Equal(largeOnHandBefore, lg.OnHandQty); // Physical OnHand not deducted yet!
        }

        // Receive & pass inspection with RestoreStock=true -> MUST increment SUN-03 OnHandQty by +1 & write InventoryMovement!
        (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch1.Id}/exchange/receive-return",
            new ReceiveExchangeReturnRequest(InspectionPassed: true, RestoreStock: true, "Good condition"))).EnsureSuccessStatusCode();

        // Duplicate receive-return MUST fail 409!
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch1.Id}/exchange/receive-return",
            new ReceiveExchangeReturnRequest(InspectionPassed: true, RestoreStock: true, "Dup"))).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sm = (await db.ProductVariants.FindAsync(vSmall.Id))!;
            Assert.Equal(smallOnHandBefore + 1, sm.OnHandQty); // Real return restock!
        }

        // Pay delta obligation via webhook -> Dispatch replacement -> MUST deduct SUN-05 OnHandQty by -1 & release ReservedQty!
        var refreshed = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        var deltaOb = refreshed!.Obligations.First(o => o.Id == accepted!.DeltaObligationId);
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-W1C-EX-{Guid.NewGuid():N}", "in", deltaOb.AmountVnd, deltaOb.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        (await seller.PostAsync($"/api/v1/after-sales/{exch1.Id}/exchange/dispatch-replacement", null)).EnsureSuccessStatusCode();

        // Duplicate dispatch-replacement MUST fail 409!
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsync($"/api/v1/after-sales/{exch1.Id}/exchange/dispatch-replacement", null)).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lg = (await db.ProductVariants.FindAsync(vLarge.Id))!;
            Assert.Equal(largeOnHandBefore - 1, lg.OnHandQty); // Real replacement physical deduction!
            Assert.Equal(largeReservedBefore, lg.ReservedQty); // Reservation cleanly released!
        }
    }

    [Fact]
    public async Task Wave1C_PreDispatchCancellation_ReleasesCommittedQtyOnce_And_BlocksPostDispatchCancellation()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        int onHandBefore, committedBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = (await db.ProductVariants.FindAsync(variant.Id))!;
            onHandBefore = v.OnHandQty;
            committedBefore = v.CommittedQty;
        }

        // Pure COD order -> Confirmed immediately, CommittedQty += 2 (OnHandQty unchanged!)
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 2))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        // Open & approve pre-dispatch Cancellation case (even if caller passes RestoreStockIfEligible=true, MUST NOT inflate OnHandQty!)
        var cancelCase = await (await customer.PostAsJsonAsync("/api/v1/after-sales/cases",
            new OpenAfterSalesCaseRequest(order!.Id, AfterSalesType.Cancellation, "Changed mind before dispatch")))
            .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{cancelCase!.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, InspectionPassed: true, RestoreStockIfEligible: true, "Approved pre-dispatch cancel")))
            .EnsureSuccessStatusCode();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = (await db.ProductVariants.FindAsync(variant.Id))!;
            Assert.Equal(onHandBefore, v.OnHandQty); // Never restock undispatched units!
            Assert.Equal(committedBefore, v.CommittedQty); // CommittedQty released cleanly!
        }

        // Now place a second order, dispatch it, and verify Cancellation approval is BLOCKED (409 CANNOT_CANCEL_AFTER_DISPATCH)!
        var order2 = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs[0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{order2!.Shipments[0].Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();

        var lateCancelCase = await (await customer.PostAsJsonAsync("/api/v1/after-sales/cases",
            new OpenAfterSalesCaseRequest(order2.Id, AfterSalesType.Cancellation, "Cancel after dispatch")))
            .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        var blockCancelResp = await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{lateCancelCase!.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, InspectionPassed: false, RestoreStockIfEligible: false, "Attempt post-dispatch cancel"));
        Assert.Equal(HttpStatusCode.Conflict, blockCancelResp.StatusCode);
        Assert.Contains("CANNOT_CANCEL_AFTER_DISPATCH", await blockCancelResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Return_RestockedCaseCannotBeRejectedOrClaimedAgain()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addrs![0].Id,
            PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1)))).Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{order!.Shipments[0].Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{order.Shipments[0].Id}/delivered", null)).EnsureSuccessStatusCode();
        var body = new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Return, "Specific returned product", order.Items[0].Id, 1);
        var c = await (await customer.PostAsJsonAsync("/api/v1/after-sales/cases", body)).Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{c!.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, true, true, "Received and inspected"))).EnsureSuccessStatusCode();
        foreach (var target in new[] { AfterSalesStatus.Rejected, AfterSalesStatus.Open, AfterSalesStatus.Approved })
        {
            var invalid = await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{c.Id}/resolve", new ResolveAfterSalesCaseRequest(target, false, false, "Reverse"));
            Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsJsonAsync("/api/v1/after-sales/cases", body)).StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.InventoryMovements.Where(m => m.ReferenceType == "AfterSalesCase" && m.ReferenceId == c.Id.ToString()).ToListAsync());
    }

    [Fact]
    public async Task PaidCancellation_ReservesRefundBeforeResolution_AndCannotBeRepeated()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addrs![0].Id,
            BuyNowItem: new BuyNowItemInput(variant.Id, 1)))).Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var obligation = order!.Obligations.First(o => o.Status == ObligationStatus.Pending && !o.IsEstimateOnly && o.Type != ObligationType.CodBalance);
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload($"TX-CANCEL-{Guid.NewGuid():N}", "in", obligation.AmountVnd,
                obligation.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }
        var body = new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Cancellation, "Cancel before production or dispatch");
        var c = await (await customer.PostAsJsonAsync("/api/v1/after-sales/cases", body)).Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        var close = new ResolveAfterSalesCaseRequest(AfterSalesStatus.Resolved, false, false, "Resolve");
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{c!.Id}/resolve", close)).StatusCode);
        (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{c.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, false, false, "Approve refund review"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{c.Id}/resolve", close)).StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cancelled = await db.Orders.SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal(obligation.AmountVnd, cancelled.PaidAmountVnd);
        Assert.Equal(0L, cancelled.RefundedAmountVnd);
        var refund = await db.RefundRecords.SingleAsync(r => r.AfterSalesCaseId == c.Id);
        Assert.Equal(RefundStatus.PendingApproval, refund.Status);
        Assert.Equal(obligation.AmountVnd, refund.AmountVnd);
        Assert.Equal($"cancellation-paid:{c.Id:N}", refund.IdempotencyKey);
    }
}
