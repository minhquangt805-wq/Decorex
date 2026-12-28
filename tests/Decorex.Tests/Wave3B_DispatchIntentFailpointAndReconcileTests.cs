using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave3B_DispatchIntentFailpointAndReconcileTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Wave3B_DispatchIntentFailpointAndReconcileTests(DecorexApiFactory factory)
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

    [Fact]
    public async Task Wave3B_ExternalAcceptThenTimeout_BlocksDuplicateAndCancel_AndReconcilesOnceWithExactStockDeduction()
    {
        var faults = _factory.Services.GetRequiredService<SimulationFaultInjector>();
        var extStore = _factory.Services.GetRequiredService<ExternalSimulatorStore>();
        faults.Reset();
        extStore.Reset();

        try
        {
            var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
            var (customer1, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
            var addrs = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
            var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
            var variantId = prod!.Variants[0].Id;

            int onHandBefore;
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                onHandBefore = (await db.ProductVariants.FindAsync(variantId))!.OnHandQty;
            }

            // Place COD-eligible confirmed order (1 unit)
            var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
                new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true,
                    BuyNowItem: new BuyNowItemInput(variantId, 1))))
                .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
            Assert.Equal(OrderStatus.Confirmed, order!.Status);
            var shipmentId = order.Shipments[0].Id;

            // Verify PolicySnapshotJson captured published legal policies (A-P1-3 / PRB-07)
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var ordRow = await db.Orders.FindAsync(order.Id);
                Assert.Contains("PublishedLegalPolicies", ordRow!.PolicySnapshotJson);
                Assert.Contains("terms-of-service", ordRow.PolicySnapshotJson);
            }

            // Inject failpoint: external GHN ACCEPTS shipment creation, then network times out before local Phase 3 commit!
            faults.FailShippingAfterExternalAccept = true;
            var failResp = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipmentId}/dispatch",
                new DispatchShipmentRequest(CarrierMode.Ghn));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failResp.StatusCode);

            // External carrier received EXACTLY 1 create call; local shipment is UnknownExternal; physical stock NOT yet deducted!
            Assert.Equal(1, extStore.CreateShipmentCallCount);
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var sh = await db.Shipments.FindAsync(shipmentId);
                Assert.Equal(DispatchIntentState.UnknownExternal, sh!.DispatchIntentState);
                Assert.Equal(ShipmentStatus.PendingDispatch, sh.Status);
                Assert.False(string.IsNullOrWhiteSpace(sh.ClientParcelReference));
                Assert.Equal(onHandBefore, (await db.ProductVariants.FindAsync(variantId))!.OnHandQty);
            }

            // Clear timeout fault: blind retry of POST /dispatch MUST BE BLOCKED (409) with ZERO second external create call!
            faults.FailShippingAfterExternalAccept = false;
            var dupRetry = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipmentId}/dispatch",
                new DispatchShipmentRequest(CarrierMode.Ghn));
            Assert.Equal(HttpStatusCode.Conflict, dupRetry.StatusCode);
            Assert.Contains("DISPATCH_PENDING_RECONCILE", await dupRetry.Content.ReadAsStringAsync());
            Assert.Equal(1, extStore.CreateShipmentCallCount);

            // Unknown external handoff is not mutable even though the local ShipmentStatus is PendingDispatch.
            var addressAfterExternalAccept = await customer1.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
                new CreateAddressAmendmentRequest("Other recipient", "0900000001", "79", "26734", "Other street", shipmentId));
            Assert.Equal(HttpStatusCode.Conflict, addressAfterExternalAccept.StatusCode);
            Assert.Contains("SHIPMENT_ALREADY_DISPATCHED", await addressAfterExternalAccept.Content.ReadAsStringAsync());

            // Cancellation while UnknownExternal MUST BE BLOCKED (409 CANNOT_CANCEL_PENDING_DISPATCH)!
            var cancelCase = await (await customer1.PostAsJsonAsync("/api/v1/after-sales/cases",
                new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Cancellation, "Cancel during unknown dispatch")))
                .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
            var cancelResolve = await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{cancelCase!.Id}/resolve",
                new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, false, false, "Try cancel"));
            Assert.Equal(HttpStatusCode.Conflict, cancelResolve.StatusCode);
            Assert.Contains("CANNOT_CANCEL_PENDING_DISPATCH", await cancelResolve.Content.ReadAsStringAsync());

            // J04 scheduled worker observes the already-created parcel without a second create; seller retry is idempotent.
            using (var worker = _factory.Services.CreateScope())
            {
                var ops = worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
                Assert.Equal(1, await ops.ReconcileObservedShipmentsAsync(default));
                Assert.Equal(0, await ops.ReconcileObservedShipmentsAsync(default));
            }
            // Reconcile unknown dispatch -> queries external carrier store, finds existing parcel, finalizes ONCE!
            var recResp = await seller.PostAsync($"/api/v1/shipments/{shipmentId}/reconcile-dispatch", null);
            recResp.EnsureSuccessStatusCode();
            var reconciled = (await recResp.Content.ReadFromJsonAsync<ShipmentDto>(JsonOpts))!;
            Assert.Equal(ShipmentStatus.Dispatched, reconciled.Status);
            Assert.False(string.IsNullOrWhiteSpace(reconciled.TrackingCode));
            Assert.Equal(1, extStore.CreateShipmentCallCount); // Still strictly 1 external create!
            Assert.True(extStore.LookupShipmentCallCount >= 1);
            var transitId = $"carrier-transit-{Guid.NewGuid():N}";
            var deliveredId = $"carrier-delivered-{Guid.NewGuid():N}";
            extStore.VerifiedCarrierEvents[transitId] = new ObservedCarrierStatus(transitId, reconciled.TrackingCode!, ShipmentStatus.InTransit, DateTimeOffset.UtcNow);
            extStore.VerifiedCarrierEvents[deliveredId] = new ObservedCarrierStatus(deliveredId, reconciled.TrackingCode!, ShipmentStatus.Delivered, DateTimeOffset.UtcNow.AddMilliseconds(1));
            using (var worker = _factory.Services.CreateScope())
            {
                var ops = worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
                Assert.Equal(2, await ops.ReconcileObservedShipmentsAsync(default));
                Assert.Equal(0, await ops.ReconcileObservedShipmentsAsync(default));
                var db = worker.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal(ShipmentStatus.Delivered, (await db.Shipments.FindAsync(shipmentId))!.Status);
            }


            // Exact 1 physical stock deduction + 1 Dispatch InventoryMovement
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var vAfter = await db.ProductVariants.FindAsync(variantId);
                Assert.Equal(onHandBefore - 1, vAfter!.OnHandQty);
                var dispatchMoves = await db.InventoryMovements
                    .Where(m => m.VariantId == variantId && m.MovementType == InventoryMovementType.Dispatch && m.ReferenceId == reconciled.TrackingCode)
                    .ToListAsync();
                Assert.Single(dispatchMoves);
            }
        }
        finally
        {
            faults.Reset();
        }
    }

    [Fact]
    public async Task Wave3B_SplitOrderParcels_ReceiveDistinctPerParcelReferencesInExternalStore()
    {
        var extStore = _factory.Services.GetRequiredService<ExternalSimulatorStore>();
        extStore.Reset();

        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer1, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);

        // Create an isolated synthetic variant (OnHand=1, AllowBackorder=true) so seeded catalog fixtures are never mutated!
        Guid mixedVariantId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var prod = await db.Products.SingleAsync(p => p.Slug == "sunflower-crochet-bouquet");
            var v = new Decorex.Api.Domain.Entities.ProductVariant
            {
                ProductId = prod.Id,
                Sku = $"W3B-SPLIT-{Guid.NewGuid():N}"[..18],
                NameVi = "W3B Split Variant",
                NameEn = "W3B Split Variant",
                PriceVnd = 210_000,
                OnHandQty = 1,
                AllowBackorder = true,
                BackorderCapacityLimit = 5,
                EstimatedLeadTimeDays = 3,
                IsActive = true
            };
            db.ProductVariants.Add(v);
            await db.SaveChangesAsync();
            mixedVariantId = v.Id;
        }

        // Order qty=2 on variant with 1 available + backorder allowed, Split delivery -> 2 separate parcels!
        var orderResponse = await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, DeliveryMode: DeliveryMode.Split, PreferCodForRemainingBalance: false,
                BuyNowItem: new BuyNowItemInput(mixedVariantId, 2)));
        Assert.True(orderResponse.IsSuccessStatusCode, await orderResponse.Content.ReadAsStringAsync());
        var order = await orderResponse.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(2, order!.Shipments.Count);

        // Pay full online obligation so order is Confirmed
        var ob = order.Obligations.First(o => o.Status == ObligationStatus.Pending);
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"W3B-SPLIT-{Guid.NewGuid():N}", "in", ob.AmountVnd, ob.PaymentReference, "LocalSimulation", "000", DateTimeOffset.UtcNow.ToString("O")));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        // Dispatch BOTH split parcels via GHN
        var sh1 = await (await seller.PostAsJsonAsync($"/api/v1/shipments/{order.Shipments[0].Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn))).Content.ReadFromJsonAsync<ShipmentDto>(JsonOpts);
        var sh2 = await (await seller.PostAsJsonAsync($"/api/v1/shipments/{order.Shipments[1].Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn))).Content.ReadFromJsonAsync<ShipmentDto>(JsonOpts);

        Assert.NotEqual(sh1!.TrackingCode, sh2!.TrackingCode);
        Assert.Equal(2, extStore.CreateShipmentCallCount);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbSh1 = await db.Shipments.FindAsync(order.Shipments[0].Id);
            var dbSh2 = await db.Shipments.FindAsync(order.Shipments[1].Id);
            Assert.False(string.IsNullOrWhiteSpace(dbSh1!.ClientParcelReference));
            Assert.False(string.IsNullOrWhiteSpace(dbSh2!.ClientParcelReference));
            Assert.NotEqual(dbSh1.ClientParcelReference, dbSh2.ClientParcelReference);
            Assert.True(extStore.ShipmentsByParcelRef.ContainsKey(dbSh1.ClientParcelReference!));
            Assert.True(extStore.ShipmentsByParcelRef.ContainsKey(dbSh2.ClientParcelReference!));
        }
    }
}
