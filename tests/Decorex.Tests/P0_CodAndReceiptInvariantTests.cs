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
public sealed class P0_CodAndReceiptInvariantTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_CodAndReceiptInvariantTests(DecorexApiFactory factory)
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
    public async Task DeliveryReceiptAndCodInvariants_RejectIllegalTransitions_PreventUnearnedLedger_And_LogDiscrepancy()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        // Place pure COD order (Confirmed, Shipment PendingDispatch, CodStatus PendingCollection)
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ship = order!.Shipments[0];
        Assert.True(ship.CodExpectedVnd > 0);

        // 1. MarkDelivered BEFORE dispatch -> 409 INVALID_SHIPMENT_TRANSITION
        var earlyDeliv = await seller.PostAsync($"/api/v1/shipments/{ship.Id}/delivered", null);
        Assert.Equal(HttpStatusCode.Conflict, earlyDeliv.StatusCode);
        Assert.Contains("INVALID_SHIPMENT_TRANSITION", await earlyDeliv.Content.ReadAsStringAsync());

        // 2. CustomerConfirmReceipt on PendingDispatch -> 409 SHIPMENT_NOT_DELIVERED (and ZERO spend ledger!)
        var earlyConfirm = await customer.PostAsync($"/api/v1/shipments/{ship.Id}/confirm-receipt", null);
        Assert.Equal(HttpStatusCode.Conflict, earlyConfirm.StatusCode);
        Assert.Contains("SHIPMENT_NOT_DELIVERED", await earlyConfirm.Content.ReadAsStringAsync());

        // 3. Dispatch -> RecordCodCollection BEFORE Delivered -> 409 SHIPMENT_NOT_DELIVERED
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null))).EnsureSuccessStatusCode();
        var earlyCod = await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(ship.CodExpectedVnd, "POD-EARLY"));
        Assert.Equal(HttpStatusCode.Conflict, earlyCod.StatusCode);
        Assert.Contains("SHIPMENT_NOT_DELIVERED", await earlyCod.Content.ReadAsStringAsync());

        // 4. Mark Delivered -> Customer confirms receipt BEFORE COD collection ->
        //    Order MUST stay Delivered (NOT Completed!) and ZERO unearned SpendLedgerEntry!
        (await seller.PostAsync($"/api/v1/shipments/{ship.Id}/delivered", null)).EnsureSuccessStatusCode();
        (await customer.PostAsync($"/api/v1/shipments/{ship.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();

        var afterUnpaidConfirm = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Delivered, afterUnpaidConfirm!.Status);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.SpendLedgerEntries.AnyAsync(e => e.OrderId == order.Id));
        }

        // 5. Invalid COD collection inputs: <= 0 amount or blank evidence -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(0, "POD-ZERO"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(-5000, "POD-NEG"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(ship.CodExpectedVnd, "   "))).StatusCode);

        // 6. Excess/mismatched COD collection -> 409 COD_AMOUNT_MISMATCH, NOT falsely paid, discrepancy logged to Seller Action Center!
        var excessCod = await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(ship.CodExpectedVnd + 50_000, "POD-EXCESS"));
        Assert.Equal(HttpStatusCode.Conflict, excessCod.StatusCode);
        Assert.Contains("COD_AMOUNT_MISMATCH", await excessCod.Content.ReadAsStringAsync());

        var orderAfterMismatch = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(0, orderAfterMismatch!.PaidAmountVnd);
        var unmatched = await seller.GetFromJsonAsync<List<UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        Assert.Contains(unmatched!, u => u.ProviderName == "CodDiscrepancy" && u.AmountVnd == ship.CodExpectedVnd + 50_000);

        // 7. Remittance BEFORE collection -> 409 COD_NOT_COLLECTED
        var earlyRemit = await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-remittance",
            new RecordCodRemittanceRequest(ship.CodExpectedVnd, "BANK-EARLY"));
        Assert.Equal(HttpStatusCode.Conflict, earlyRemit.StatusCode);
        Assert.Contains("COD_NOT_COLLECTED", await earlyRemit.Content.ReadAsStringAsync());

        // 8. Exact COD collection -> settles customer liability, completes order (since receipt already confirmed),
        //    and writes exactly 1 derived SpendLedgerEntry BEFORE carrier remittance (FR-20 separation)!
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(ship.CodExpectedVnd, "GHN-POD-EXACT"))).EnsureSuccessStatusCode();

        var completedOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Completed, completedOrder!.Status);
        Assert.Equal(completedOrder.TotalAmountVnd, completedOrder.PaidAmountVnd);
        Assert.Equal(CodStatus.CollectedPendingRemittance, completedOrder.Shipments[0].CodStatus);

        // Duplicate COD collection -> 409 COD_ALREADY_COLLECTED
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection",
            new RecordCodCollectionRequest(ship.CodExpectedVnd, "GHN-POD-DUP"))).StatusCode);

        // 9. Over-remittance rejected (409 COD_REMITTANCE_MISMATCH); exact remittance succeeds and does NOT change order.PaidAmountVnd; duplicate rejected
        var overRemit = await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-remittance",
            new RecordCodRemittanceRequest(ship.CodExpectedVnd + 10_000, "VCB-OVER"));
        Assert.Equal(HttpStatusCode.Conflict, overRemit.StatusCode);
        Assert.Contains("COD_REMITTANCE_MISMATCH", await overRemit.Content.ReadAsStringAsync());

        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-remittance",
            new RecordCodRemittanceRequest(ship.CodExpectedVnd, "VCB-EXACT-01"))).EnsureSuccessStatusCode();

        var afterRemit = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(CodStatus.Remitted, afterRemit!.Shipments[0].CodStatus);
        Assert.Equal(afterRemit.TotalAmountVnd, afterRemit.PaidAmountVnd);

        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-remittance",
            new RecordCodRemittanceRequest(ship.CodExpectedVnd, "VCB-DUP-02"))).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entries = await db.SpendLedgerEntries.Where(e => e.OrderId == order.Id).ToListAsync();
            Assert.Single(entries);
            Assert.Equal(order.SubtotalVnd - order.VoucherDiscountVnd, entries[0].SignedAmountVnd);
        }
    }

    [Fact]
    public async Task SplitOrderFulfillment_And_ConcurrentReceiptAndCodCalls_CompleteIdempotentlyWithSingleLedgerEntry()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var stocked = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var mto = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/pastel-bunny-amigurumi", JsonOpts);

        // Build mixed split order (Wave 1 stocked + Wave 2 backorder)
        (await customer.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(stocked!.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        (await customer.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(mto!.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, DeliveryMode.Split, PreferCodForRemainingBalance: true)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(2, order!.Shipments.Count);

        // Pay immediate deposit via simulated webhook so order is Confirmed
        var depOb = order.Obligations.First(o => o.Status == ObligationStatus.Pending);
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-SPLIT-{Guid.NewGuid():N}", "in", depOb.AmountVnd, depOb.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        var ship1 = order.Shipments[0];
        var ship2 = order.Shipments[1];

        // Dispatch & deliver Wave 1 ONLY, confirm receipt on Wave 1 -> order MUST NOT complete yet & 0 ledger entries!
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship1.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{ship1.Id}/delivered", null)).EnsureSuccessStatusCode();
        if (ship1.CodExpectedVnd > 0)
            (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship1.Id}/cod-collection", new RecordCodCollectionRequest(ship1.CodExpectedVnd, "POD-W1"))).EnsureSuccessStatusCode();
        (await customer.PostAsync($"/api/v1/shipments/{ship1.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();

        var midOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.NotEqual(OrderStatus.Completed, midOrder!.Status);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.SpendLedgerEntries.AnyAsync(e => e.OrderId == order.Id));
        }

        // Dispatch & deliver Wave 2, then fire CONCURRENT COD collection + CONCURRENT confirm-receipt requests!
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{ship2.Id}/delivered", null)).EnsureSuccessStatusCode();

        var tasks = new List<Task<HttpResponseMessage>>
        {
            customer.PostAsync($"/api/v1/shipments/{ship2.Id}/confirm-receipt", null),
            customer.PostAsync($"/api/v1/shipments/{ship2.Id}/confirm-receipt", null)
        };
        if (ship2.CodExpectedVnd > 0)
        {
            tasks.Add(seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/cod-collection", new RecordCodCollectionRequest(ship2.CodExpectedVnd, "POD-W2-A")));
            tasks.Add(seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/cod-collection", new RecordCodCollectionRequest(ship2.CodExpectedVnd, "POD-W2-B")));
        }

        var responses = await Task.WhenAll(tasks);
        // Both confirm-receipt calls succeed idempotently; of the two concurrent COD collections, exactly 1 succeeds (200) and 1 fails (409)!
        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);
        if (ship2.CodExpectedVnd > 0)
        {
            var codStatuses = new[] { responses[2].StatusCode, responses[3].StatusCode };
            Assert.Contains(HttpStatusCode.OK, codStatuses);
            Assert.Contains(HttpStatusCode.Conflict, codStatuses);
        }

        var finalOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Completed, finalOrder!.Status);
        Assert.Equal(finalOrder.TotalAmountVnd, finalOrder.PaidAmountVnd);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ledger = await db.SpendLedgerEntries.Where(e => e.OrderId == order.Id).ToListAsync();
            Assert.Single(ledger);
            var completionNotice = await db.Notifications.SingleAsync(n => n.Category == "N26" && n.SourceEventId == order.Id.ToString());
            Assert.Equal(finalOrder.CustomerId, completionNotice.RecipientUserId);
            Assert.Equal(2, await db.Notifications.CountAsync(n => n.Category == "N24" && n.RecipientUserId == finalOrder.CustomerId));
            if (ship2.CodExpectedVnd > 0)
            {
                Assert.Equal(1, await db.CodCollections.CountAsync(c => c.ShipmentId == ship2.Id));
                Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N27" && n.SourceEventId == $"{ship2.Id}:collection"));
            }
        }
    }
}
