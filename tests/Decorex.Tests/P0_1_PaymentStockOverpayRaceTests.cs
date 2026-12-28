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
public sealed class P0_1_PaymentStockOverpayRaceTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_1_PaymentStockOverpayRaceTests(DecorexApiFactory factory)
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
    public async Task P0_1_OverpayAllocatesOnlyObligation_PhysicalStockDeductedOnlyAtDispatch_And_OS03LatePaymentRace()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var c1Addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var c2Addresses = await customer2.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var cats = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);

        // Create a controlled variant with OnHand = 5
        var slug = $"p01-inv-{Guid.NewGuid():N}"[..24];
        var prod = await (await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            slug, "Len P01 Test", "P01 Wool Test", "Mô tả", "Desc",
            cats![0].Id, null, ProductKind.Stocked, IsPublished: true,
            new List<CreateProductVariantRequest>
            {
                new($"P01-{Guid.NewGuid():N}"[..12], "Tiêu chuẩn", "Standard", 200_000, 5, false, 0, 3, null)
            }))).Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        var variantId = prod!.Variants[0].Id;

        // 1. Place online-payment order for qty 2 -> OnHand=5, Reserved=2, Committed=0
        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(c1Addresses![0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variantId, 2))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = await db.ProductVariants.FindAsync(variantId);
            Assert.Equal(5, v!.OnHandQty);
            Assert.Equal(2, v.ReservedQty);
            Assert.Equal(0, v.CommittedQty);
        }

        // 2. Overpay by +70,000 VND via SePay webhook -> PaidAmountVnd == exact obligation (NOT +70k!), excess preserved as Unmatched!
        //    AND physical stock OnHandQty STAYS 5 (Reserved=0, Committed=2) until dispatch!
        var ob = order!.Obligations.First();
        var overpayAmount = ob.AmountVnd + 70_000;
        using (var whReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            whReq.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            whReq.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-OVERPAY-{Guid.NewGuid():N}", "in", overpayAmount, ob.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(whReq)).EnsureSuccessStatusCode();
        }

        var paidOrder = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, paidOrder!.Status);
        Assert.Equal(ob.AmountVnd, paidOrder.PaidAmountVnd); // Strictly allocated amount only!

        var unmatched = await seller.GetFromJsonAsync<List<UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        Assert.Contains(unmatched!, u => u.AmountVnd == 70_000 && u.PaymentReference.Contains("EXCESS:"));
        var derived = Assert.Single(unmatched!, u => u.AmountVnd == 70_000 && u.PaymentReference.Contains("EXCESS:"));
        Assert.NotNull(derived.ParentPaymentTransactionId);
        using (var lineage = _factory.Services.CreateScope())
        {
            var db = lineage.ServiceProvider.GetRequiredService<AppDbContext>();
            var parent = await db.PaymentTransactions.FindAsync(derived.ParentPaymentTransactionId!.Value);
            Assert.Equal(overpayAmount, parent!.AmountVnd);
            Assert.Null(parent.ParentPaymentTransactionId);
            Assert.Equal(ob.AmountVnd, await db.PaymentAllocations.Where(a => a.PaymentTransactionId == parent.Id).SumAsync(a => a.AllocatedAmountVnd));
            Assert.Equal(overpayAmount, ob.AmountVnd + derived.AmountVnd);
        }


        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = await db.ProductVariants.FindAsync(variantId);
            Assert.Equal(5, v!.OnHandQty);     // Still physically on hand!
            Assert.Equal(0, v.ReservedQty);
            Assert.Equal(2, v.CommittedQty);   // Committed unshipped!
        }

        // 3. Dispatch shipment -> physical OnHandQty deducted ONCE (5 -> 3), Committed=0, double-dispatch blocked!
        var shipId = paidOrder.Shipments[0].Id;
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null))).EnsureSuccessStatusCode();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = await db.ProductVariants.FindAsync(variantId);
            Assert.Equal(3, v!.OnHandQty);
            Assert.Equal(0, v.ReservedQty);
            Assert.Equal(0, v.CommittedQty);
        }

        var doubleDispatch = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, doubleDispatch.StatusCode);

        // 4. O-S03 Late-Payment Expiry Race with 2 buyers on scarce 1-unit SKU:
        //    Buyer 1 orders 1 -> expires & released -> Buyer 2 grabs & pays for that 1 -> Buyer 1 pays late -> preserved for Action Center (NO oversell!)
        var scarceSlug = $"p01-os03-{Guid.NewGuid():N}"[..24];
        var scarceProd = await (await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            scarceSlug, "Len Hiếm O-S03", "Scarce O-S03", "Mô tả", "Desc",
            cats[0].Id, null, ProductKind.Stocked, IsPublished: true,
            new List<CreateProductVariantRequest>
            {
                new($"OS03-{Guid.NewGuid():N}"[..12], "Unique", "Unique", 300_000, 1, false, 0, 3, null)
            }))).Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        var scarceVarId = scarceProd!.Variants[0].Id;

        var b1Order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(c1Addresses[0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(scarceVarId, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var b1Ob = b1Order!.Obligations.First();

        // Backdate Buyer 1's reservation expiry & release via maintenance
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var res = await db.StockReservations.FirstAsync(r => r.OrderId == b1Order.Id);
            res.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        (await seller.PostAsync("/api/v1/operations/run-maintenance", null)).EnsureSuccessStatusCode();

        // Buyer 2 immediately buys & pays for the 1 released unit
        var b2Order = await (await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(c2Addresses![0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(scarceVarId, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var b2Ob = b2Order!.Obligations.First();
        using (var wh2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh2.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh2.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-B2-{Guid.NewGuid():N}", "in", b2Ob.AmountVnd, b2Ob.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh2)).EnsureSuccessStatusCode();
        }

        // Now Buyer 1's late payment arrives -> stock is gone -> MUST NOT revive order; preserved as LatePaymentPreservedForActionCenter!
        using var whLate = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        whLate.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        whLate.Content = JsonContent.Create(new SePayWebhookPayload(
            $"TX-B1-LATE-{Guid.NewGuid():N}", "in", b1Ob.AmountVnd, b1Ob.PaymentReference, "LocalSimulation", null));
        var lateResp = await (await _guest.SendAsync(whLate)).Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("LatePaymentPreservedForActionCenter", lateResp!.Status);
        Assert.Equal(0, lateResp.AllocatedAmountVnd);

        var b1After = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{b1Order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Cancelled, b1After!.Status);
        Assert.Equal(0, b1After.PaidAmountVnd);
    }
}
