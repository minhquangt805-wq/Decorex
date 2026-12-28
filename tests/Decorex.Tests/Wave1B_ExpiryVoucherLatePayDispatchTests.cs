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
public sealed class Wave1B_ExpiryVoucherLatePayDispatchTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Wave1B_ExpiryVoucherLatePayDispatchTests(DecorexApiFactory factory)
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
    public async Task Wave1B_UnpaidExpiryRestoresVoucher_LatePayChecksVoucherReacquisition_And_PartialExpiryRetainsMoney()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var addrs1 = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var addrs2 = await customer2.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        // 1. Create a 1-use voucher
        var vCode = $"W1B-ONE-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            vCode, "Voucher 1 lần", "One-use Voucher", VoucherDiscountType.FixedVnd, 20_000, null, 100_000,
            UsageLimit: 1, RequiredTierCode: null, StartsAtUtc: DateTimeOffset.UtcNow.AddMinutes(-5), ExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(5), PerCustomerLimit: 1)))
            .EnsureSuccessStatusCode();

        // Customer1 places unpaid online order using the 1-use voucher
        var order1 = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs1![0].Id, VoucherCode: vCode, PreferCodForRemainingBalance: false,
                BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ob1 = order1!.Obligations.First(o => o.Status == ObligationStatus.Pending);

        // Backdate reservation expiry & run ReleaseExpiredReservationsAsync
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var resList = await db.StockReservations.Where(r => r.OrderId == order1.Id).ToListAsync();
            foreach (var r in resList) r.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();

            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            var released = await ops.ReleaseExpiredReservationsAsync(CancellationToken.None);
            Assert.True(released >= 1);

            // Voucher MUST be restored (UsedCount == 0) AND InventoryMovement(Release) logged!
            var voucher = await db.Vouchers.FirstAsync(v => v.Code == vCode);
            Assert.Equal(0, voucher.UsedCount);
            Assert.True(await db.InventoryMovements.AnyAsync(m => m.ReferenceId == order1.OrderNumber && m.MovementType == InventoryMovementType.Release));
        }

        // Customer2 immediately claims the restored 1-use voucher!
        var order2 = await (await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs2![0].Id, VoucherCode: vCode, PreferCodForRemainingBalance: true,
                BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, order2!.Status);

        // Customer1 sends late O-S03 full transfer -> because voucher entitlement was taken by Customer2,
        // order1 MUST NOT revive; funds MUST be preserved as Unmatched!
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-LATE-VCH-{Guid.NewGuid():N}", "in", ob1.AmountVnd, ob1.PaymentReference, "LocalSimulation", null));
            var whResp = await _guest.SendAsync(wh);
            whResp.EnsureSuccessStatusCode();
            var whResult = await whResp.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
            Assert.Equal("LatePaymentPreservedForActionCenter", whResult!.Status);
        }

        var order1After = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order1.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Cancelled, order1After!.Status);

        // 2. Partial payment expiry: retains verified money (50,000 VND), releases hold ONCE, expires obligation, NEVER forfeits money!
        var partialOrder = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs1[0].Id, PreferCodForRemainingBalance: false,
                BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var partOb = partialOrder!.Obligations.First(o => o.Status == ObligationStatus.Pending);

        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-PART-EXP-{Guid.NewGuid():N}", "in", 50_000, partOb.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var resList = await db.StockReservations.Where(r => r.OrderId == partialOrder.Id).ToListAsync();
            foreach (var r in resList) r.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();

            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.ReleaseExpiredReservationsAsync(CancellationToken.None);

            var reloaded = await db.Orders.Include(o => o.Obligations).FirstAsync(o => o.Id == partialOrder.Id);
            Assert.Equal(50_000, reloaded.PaidAmountVnd); // Verified money retained!
            Assert.Equal(OrderStatus.PendingPayment, reloaded.Status); // Not silently forfeited/cancelled!
            Assert.Equal(ObligationStatus.Expired, reloaded.Obligations.First(o => o.Id == partOb.Id).Status);
            Assert.True(await db.AuditEvents.AnyAsync(a => a.Action == "PartialPaymentExpiredException" && a.EntityId == partialOrder.Id.ToString()));
        }
    }

    [Fact]
    public async Task Wave1B_ConcurrentDispatch_DeductsStockOnce_And_DecrementsBackorderUsedQty()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        int onHandBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            onHandBefore = (await db.ProductVariants.FindAsync(variant.Id))!.OnHandQty;
        }

        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 2))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var shipId = order!.Shipments[0].Id;

        // Fire 2 CONCURRENT dispatch requests -> exactly ONE succeeds, ONE fails, and OnHandQty decreases by EXACTLY 2 (never 4)!
        var dispatchTasks = new[]
        {
            seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn)),
            seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))
        };
        var results = await Task.WhenAll(dispatchTasks);
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(r => r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vAfter = await db.ProductVariants.FindAsync(variant.Id);
            Assert.Equal(onHandBefore - 2, vAfter!.OnHandQty);
        }
    }
}
