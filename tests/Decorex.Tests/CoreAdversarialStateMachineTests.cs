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
public sealed class CoreAdversarialStateMachineTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private async Task<HttpResponseMessage> Webhook(HttpClient guest, string id, long amount, string reference)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        request.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        request.Content = JsonContent.Create(new SePayWebhookPayload(id, "in", amount, reference, "LocalSimulation", "000"));
        return await guest.SendAsync(request);
    }

    // Deterministic seeds make failing interleavings reproducible. This test is not a
    // benchmark; its oracle is an invariant across the API, database and receipt ledger.
    [Theory]
    [InlineData(701)]
    [InlineData(1907)]
    public async Task CompetingCheckoutAndReceiptReplay_PreserveStockCapacityMoneyAndOwnership(int seed)
    {
        using var guest = factory.CreateClient();
        using var customer1 = await Login(DevelopmentDataSeeder.Customer1Email);
        using var customer2 = await Login(DevelopmentDataSeeder.Customer2Email);
        using var seller = await Login(DevelopmentDataSeeder.SellerEmail);
        var customers = new[] { customer1, customer2 };
        var addresses = new Guid[2];
        for (int i = 0; i < customers.Length; i++)
            addresses[i] = (await customers[i].GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts))![0].Id;

        var categories = await guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var created = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"adversarial-{seed}", "Synthetic bounded SKU", "Synthetic bounded SKU", "Test only", "Test only",
            categories![0].Id, null, ProductKind.Stocked, true,
            [new CreateProductVariantRequest($"ADV-{seed}", "Mẫu", "Sample", 200_000, 3, true, 2, 3, null)]));
        created.EnsureSuccessStatusCode();
        var variantId = (await created.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts))!.Variants[0].Id;

        // Restrict the global cap to the same two additional made-to-order units.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = await db.StoreSettings.SingleAsync();
            settings.GlobalBackorderCapacityLimit = 2;
            await db.SaveChangesAsync();
        }

        var rng = new Random(seed);
        var slots = Enumerable.Range(0, 9).OrderBy(_ => rng.Next()).ToArray();
        var requests = slots.Select(i => (Index: i, Actor: i % 2, Body: new PlaceOrderRequest(addresses[i % 2],
            PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variantId, 1),
            IdempotencyKey: $"ADV-{seed}-{i}"))).ToArray();
        var attempts = await Task.WhenAll(requests.Select(async r =>
        {
            using var response = await customers[r.Actor].PostAsJsonAsync("/api/v1/orders", r.Body);
            var result = response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts)
                : null;
            if (result is null) Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict });
            return (r.Actor, r.Body, Order: result);
        }));
        var winners = attempts.Where(a => a.Order is not null).ToArray();
        Assert.Equal(5, winners.Length);
        Assert.Equal(5, winners.Select(w => w.Order!.Id).Distinct().Count());

        async Task AssertInventory()
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var variant = await db.ProductVariants.SingleAsync(v => v.Id == variantId);
            var holds = await db.StockReservations.Where(r => r.VariantId == variantId && !r.IsReleased && !r.IsDispatched).ToListAsync();
            Assert.Equal(3, variant.OnHandQty); // No dispatch has occurred.
            Assert.Equal(variant.ReservedQty, holds.Where(r => !r.IsBackorderAllocation && !r.IsCommitted).Sum(r => r.Quantity));
            Assert.Equal(variant.CommittedQty, holds.Where(r => !r.IsBackorderAllocation && r.IsCommitted).Sum(r => r.Quantity));
            Assert.Equal(variant.BackorderUsedQty, holds.Where(r => r.IsBackorderAllocation).Sum(r => r.Quantity));
            Assert.InRange(variant.ReservedQty + variant.CommittedQty, 0, 3);
            Assert.InRange(variant.BackorderUsedQty, 0, 2);
        }
        await AssertInventory();

        foreach (var winner in winners)
        {
            // Replay same key/body twice while all stock and capacity are reserved.
            var replies = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => customers[winner.Actor].PostAsJsonAsync("/api/v1/orders", winner.Body)));
            foreach (var reply in replies)
            {
                using (reply)
                {
                    reply.EnsureSuccessStatusCode();
                    Assert.Equal(winner.Order!.Id, (await reply.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts))!.Id);
                }
            }
            var changed = winner.Body with { BuyNowItem = new BuyNowItemInput(variantId, 2) };
            using var conflict = await customers[winner.Actor].PostAsJsonAsync("/api/v1/orders", changed);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            using var leak = await customers[1 - winner.Actor].GetAsync($"/api/v1/orders/{winner.Order!.Id}");
            Assert.Contains(leak.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        }

        // Mixed payment sequences: one deliberately stays partial; others receive
        // exact remaining funds or an overpayment, with concurrent duplicate callbacks.
        var transfers = winners.Select((w, i) =>
        {
            var obligation = Assert.Single(w.Order!.Obligations, o => o.Status == ObligationStatus.Pending && !o.IsEstimateOnly);
            var amount = i == 0 ? obligation.AmountVnd / 2 : obligation.AmountVnd + (i % 2 == 0 ? 7_000 : 0);
            return (Order: w.Order!, Obligation: obligation, Id: $"ADV-TX-{seed}-{i}", Amount: amount,
                Expected: Math.Min(amount, obligation.AmountVnd), Excess: Math.Max(0, amount - obligation.AmountVnd));
        }).ToArray();
        var shuffled = transfers.SelectMany(t => Enumerable.Repeat(t, 3)).OrderBy(_ => rng.Next()).ToArray();
        var webhookResponses = await Task.WhenAll(shuffled.Select(t => Webhook(guest, t.Id, t.Amount, t.Obligation.PaymentReference)));
        foreach (var response in webhookResponses) { using (response) response.EnsureSuccessStatusCode(); }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var t in transfers)
            {
                var payment = await db.PaymentTransactions.SingleAsync(p => p.ProviderTransactionId == t.Id);
                var allocation = await db.PaymentAllocations.Where(a => a.PaymentTransactionId == payment.Id).SumAsync(a => a.AllocatedAmountVnd);
                var excess = await db.PaymentTransactions.Where(p => p.ParentPaymentTransactionId == payment.Id).SumAsync(p => (long?)p.AmountVnd) ?? 0;
                Assert.Equal(t.Expected, allocation);
                Assert.Equal(t.Excess, excess);
                Assert.Equal(t.Amount, allocation + excess);
                var order = await db.Orders.SingleAsync(o => o.Id == t.Order.Id);
                Assert.Equal(t.Expected, order.PaidAmountVnd);
                Assert.Equal(t.Expected == t.Obligation.AmountVnd ? OrderStatus.Confirmed : OrderStatus.PendingPayment, order.Status);
            }
            var partial = transfers[0];
            var holds = await db.StockReservations.Where(r => r.OrderId == partial.Order.Id).ToListAsync();
            foreach (var hold in holds) hold.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            var obligation = await db.PaymentObligations.SingleAsync(o => o.Id == partial.Obligation.Id);
            obligation.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().ReleaseExpiredReservationsAsync(CancellationToken.None);
            Assert.Equal(partial.Expected, (await db.Orders.SingleAsync(o => o.Id == partial.Order.Id)).PaidAmountVnd);
            Assert.All(await db.StockReservations.Where(r => r.OrderId == partial.Order.Id).ToListAsync(), r => Assert.True(r.IsReleased));
        }
        await AssertInventory();
    }
}
