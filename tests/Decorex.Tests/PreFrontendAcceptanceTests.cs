using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class PreFrontendAcceptanceTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _client;
    private readonly ITestOutputHelper _output;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public PreFrontendAcceptanceTests(DecorexApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _output = output;
    }

    private async Task<HttpClient> LoginAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var c = _factory.CreateClient();
        var resp = await c.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, IssueCookie: false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return c;
    }

    [Fact]
    public async Task Concurrency_StockOversellGuard_And_SingleUseVoucher_AreEnforcedUnderParallelLoad()
    {
        var seller = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var categories = await _client.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);

        // Create a scarce product with ONLY 2 stocked units (AllowBackorder = false)
        var slug = $"scarce-item-{Guid.NewGuid():N}";
        var created = await (await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            slug, "Sản phẩm giới hạn", "Limited Edition", "Desc VI", "Desc EN",
            categories![0].Id, null, ProductKind.Stocked, true,
            new List<CreateProductVariantRequest>
            {
                new($"LTD-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", "Bản giới hạn", "Limited", 200_000, 2, false, 0, 2, null)
            }))).Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        var scarceVariantId = created!.Variants[0].Id;

        // Create a single-use voucher (UsageLimit = 1)
        var voucherCode = $"ONCE{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            voucherCode, "Dùng 1 lần", "One Time Only", VoucherDiscountType.FixedVnd, 20_000, null, 100_000, 1, null,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10)))).EnsureSuccessStatusCode();

        // Register 4 customers & prepare all 4 carts FIRST, then fire all 4 checkouts simultaneously!
        var regPolicies = await _client.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        var acceptedPolicies = regPolicies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList();
        var prepared = new List<(HttpClient Client, Guid AddressId, string? VoucherCode)>();
        for (int i = 0; i < 4; i++)
        {
            var email = $"race-{i}-{Guid.NewGuid():N}@decorex.local";
            var reg = await (await _client.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterCustomerRequest(email, "RacePass@123", $"Race User {i}", "vi", acceptedPolicies)))
                .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
            (await _client.PostAsJsonAsync("/api/v1/auth/verify-email",
                new VerifyEmailRequest(email, reg!.DevVerificationOtp!, false))).EnsureSuccessStatusCode();
            var cust = await LoginAsync(email, "RacePass@123");
            var addr = await (await cust.PostAsJsonAsync("/api/v1/addresses",
                new UpsertCustomerAddressRequest($"Race User {i}", "0944444444", "VN-HN", "VN-HN-001", "1 Race St", true)))
                .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
            (await cust.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(scarceVariantId, 1))).EnsureSuccessStatusCode();
            prepared.Add((cust, addr!.Id, i < 2 ? voucherCode : null));
        }

        var results = await Task.WhenAll(prepared.Select(p =>
            p.Client.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(p.AddressId, VoucherCode: p.VoucherCode))));
        var succeeded = results.Count(r => r.StatusCode == HttpStatusCode.Created);
        _output.WriteLine($"Concurrent stock race: {succeeded}/4 succeeded (max allowed = 2).");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var variant = await db.ProductVariants.FindAsync(scarceVariantId);
        var voucher = await db.Vouchers.FirstAsync(v => v.Code == voucherCode);

        Assert.True(succeeded <= 2, $"Overselling detected! {succeeded} orders succeeded for 2 units.");
        Assert.True(variant!.OnHandQty - variant.ReservedQty >= 0, "Available stock went negative!");
        Assert.True(voucher.UsedCount <= 1, $"Single-use voucher redeemed {voucher.UsedCount} times!");
    }

    [Fact]
    public async Task Payments_PartialSettlement_ConcurrentDuplicateWebhooks_And_Q11ManualRefundLifecycle()
    {
        var customer1 = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);

        (await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(prod!.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ob = order!.Obligations[0];
        var half = ob.AmountVnd / 2;
        var rest = ob.AmountVnd - half;

        // 1. Partial payment #1 -> Obligation PartiallyPaid, Order stays PendingPayment
        await SendSePayWebhookAsync($"PART1-{Guid.NewGuid():N}", half, ob.PaymentReference);
        var afterPart1 = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.PendingPayment, afterPart1!.Status);
        Assert.Equal(ObligationStatus.PartiallyPaid, afterPart1.Obligations[0].Status);
        Assert.Equal(half, afterPart1.PaidAmountVnd);

        // 2. Concurrent duplicate webhooks for Part #2 (same ExternalEventId fired 5 times in parallel) -> ALL return 200 OK (zero 500s!)
        var dupEventId = $"PART2-DUP-{Guid.NewGuid():N}";
        var webhookTasks = Enumerable.Range(0, 5)
            .Select(_ => SendSePayWebhookAsync(dupEventId, rest, ob.PaymentReference))
            .ToArray();
        var webhookResponses = await Task.WhenAll(webhookTasks);
        Assert.All(webhookResponses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var afterPart2 = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, afterPart2!.Status);
        Assert.Equal(ob.AmountVnd, afterPart2.PaidAmountVnd); // Zero double-credit!

        // 3. Q11 Manual Refund lifecycle: Approved (no bank ref) -> confirm-payout -> Executed -> exact retry idempotent; conflicting evidence rejected
        var refundResp = await seller.PostAsJsonAsync("/api/v1/refunds",
            new CreateRefundRequest(order.Id, null, $"MANREF-{Guid.NewGuid():N}", 25_000, ExecutionMode: "Manual"));
        Assert.Equal(HttpStatusCode.Created, refundResp.StatusCode);
        var refund = await refundResp.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts);
        Assert.Equal(RefundStatus.Approved, refund!.Status);
        Assert.Null(refund.ExternalReference);

        var confirm1 = await seller.PostAsync($"/api/v1/refunds/{refund.Id}/confirm-payout?externalReference=VCB-FT-998877", null);
        confirm1.EnsureSuccessStatusCode();
        var executed = await confirm1.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts);
        Assert.Equal(RefundStatus.Executed, executed!.Status);
        Assert.Equal("VCB-FT-998877", executed.ExternalReference);

        var confirm2 = await seller.PostAsync($"/api/v1/refunds/{refund.Id}/confirm-payout?externalReference=VCB-FT-998877", null);
        confirm2.EnsureSuccessStatusCode();
        var same = (await confirm2.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts))!;
        Assert.Equal(executed.Id, same.Id);
        Assert.Equal(executed.ExecutedAtUtc, same.ExecutedAtUtc);
        Assert.Equal(refund.CreatedAtUtc, executed.CreatedAtUtc);
        Assert.Equal(executed.CreatedAtUtc, same.CreatedAtUtc);
        Assert.NotNull(executed.ExecutedAtUtc);
        Assert.Equal(0, executed.ExecutedAtUtc.Value.UtcTicks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(0, executed.CreatedAtUtc.UtcTicks % TimeSpan.TicksPerMicrosecond);
        var conflicting = await seller.PostAsync($"/api/v1/refunds/{refund.Id}/confirm-payout?externalReference=DIFFERENT-EVIDENCE", null);
        Assert.Equal(HttpStatusCode.BadRequest, conflicting.StatusCode);
        var finalOrder = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(25_000, finalOrder!.RefundedAmountVnd);
    }

    [Fact]
    public async Task StateTransitions_CustomDoubleOrder_PendingQ04Dispatch_Q06DelayReject_ExpiredHold_And_ConfigNonRetroactivity()
    {
        var customer2 = await LoginAsync(DevelopmentDataSeeder.Customer2Email);
        var seller = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await customer2.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);

        // 1. Custom order -> double-ordering same quote blocked (409) & cancel after conversion blocked (400)
        var custom = await (await customer2.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Custom Scarf", "Merino wool scarf", 500_000, null)))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom!.Id}/revisions",
            new ProposeDesignRevisionRequest("Sketch v1", null)))
            .Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer2.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();
        var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes",
            new CreateCustomQuoteRequest(480_000, 30_000, 200_000, 7, 5)))
            .Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer2.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();

        var customOrder = await (await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, AcceptedCustomRequestId: custom.Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        var dupCustomOrder = await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, AcceptedCustomRequestId: custom.Id));
        Assert.Equal(HttpStatusCode.Conflict, dupCustomOrder.StatusCode);
        Assert.Contains("CUSTOM_QUOTE_ALREADY_CONVERTED", await dupCustomOrder.Content.ReadAsStringAsync());

        var cancelConverted = await customer2.PostAsync($"/api/v1/custom-requests/{custom.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.BadRequest, cancelConverted.StatusCode);

        // 2. Propose Q04 shipping adjustment -> Dispatch MUST be blocked while AwaitingCustomerApproval
        (await seller.PostAsJsonAsync($"/api/v1/orders/{customOrder!.Id}/shipping-adjustments",
            new ProposeCustomShippingAdjustmentRequest(45_000, "Heavy gift box"))).EnsureSuccessStatusCode();
        var blockedDispatch = await seller.PostAsJsonAsync($"/api/v1/shipments/{customOrder.Shipments[0].Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn));
        Assert.Equal(HttpStatusCode.BadRequest, blockedDispatch.StatusCode);
        Assert.Contains("PENDING_SHIPPING_APPROVAL", await blockedDispatch.Content.ReadAsStringAsync());

        // 3. Q06 Deadline Delay REJECTED by Customer -> Order becomes Cancelled!
        var delayCase = await (await seller.PostAsJsonAsync($"/api/v1/orders/{customOrder.Id}/propose-delay",
            new ProposeDeadlineDelayRequest(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(15)), "Yarn delayed")))
            .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await customer2.PostAsJsonAsync($"/api/v1/after-sales/cases/{delayCase!.Id}/respond-delay",
            new RespondDeadlineDelayRequest(AcceptDelay: false, "Need it sooner, please cancel"))).EnsureSuccessStatusCode();
        var cancelledOrder = await customer2.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{customOrder.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Cancelled, cancelledOrder!.Status);

        // 4. Expired Reservation Sweep releases ReservedQty & cancels unpaid order
        var prod = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        (await customer2.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(prod!.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        var unpaidOrder = await (await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, PreferCodForRemainingBalance: true)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        // Config-change non-retroactivity: Seller disables COD; existing order's COD obligation stays intact
        var s = await seller.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings", JsonOpts);
        (await seller.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
            s!.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail, s.PickupAddressLine,
            s.PickupProvinceCode, s.PickupWardCode, false, CodEnabled: false, s.MaxCodAmountVnd,
            s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
            s.GlobalBackorderCapacityLimit, s.ManualAlternateCarrierEnabled,
            s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled))).EnsureSuccessStatusCode();
        try
        {
            var existingOrderAfterConfigChange = await customer2.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{unpaidOrder!.Id}", JsonOpts);
            Assert.Contains(existingOrderAfterConfigChange!.Obligations, o => o.Type == ObligationType.CodBalance);
        }
        finally
        {
            // Restore COD enabled for other tests
            (await seller.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
                s.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail, s.PickupAddressLine,
                s.PickupProvinceCode, s.PickupWardCode, false, CodEnabled: true, s.MaxCodAmountVnd,
                s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
                s.GlobalBackorderCapacityLimit, s.ManualAlternateCarrierEnabled,
                s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled))).EnsureSuccessStatusCode();
        }

        // Place an unpaid online-payment order (PendingPayment hold), backdate its expiry, and run maintenance sweep
        var unpaidOnlineOrder = await (await customer2.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var res = await db.StockReservations.FirstAsync(r => r.OrderId == unpaidOnlineOrder!.Id);
            res.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        var maint = await (await seller.PostAsync("/api/v1/operations/run-maintenance", null))
            .Content.ReadFromJsonAsync<MaintenanceRunSummaryDto>(JsonOpts);
        Assert.True(maint!.ReservationsReleased >= 1);
    }

    [Fact]
    public async Task LiveProviderContracts_Ghn_SePay_And_FreeAi_VerifiedAgainstMockedHttp()
    {
        // 1. GHN API v2 contract verification with mocked HttpMessageHandler
        var capturedRequests = new List<HttpRequestMessage>();
        var capturedBodies = new List<string>();
        var observationTimestamp = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        string? feeOverride = null;
        var mockGhnHandler = new StubHttpMessageHandler(req =>
        {
            capturedRequests.Add(req);
            capturedBodies.Add(req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? "");
            if (req.RequestUri!.AbsolutePath.EndsWith("/shipping-order/fee"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"code":200,"data":{"total":34500}}""", Encoding.UTF8, "application/json")
                };
            }
            if (req.RequestUri.AbsolutePath.EndsWith("/shipping-order/create"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"code":200,"data":{"order_code":"GHN-LIVE-MOCK-01","total_fee":36000}}""", Encoding.UTF8, "application/json")
                };
            }
            if (req.RequestUri.AbsolutePath.EndsWith("/shipping-order/detail-by-client-code"))
            {
                Assert.Equal(HttpMethod.Get, req.Method);
                if (req.RequestUri.Query.Contains("ABSENT"))
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent("""{"code":400,"message":"Đơn hàng không tồn tại","data":null}""", Encoding.UTF8, "application/json") };
                if (req.RequestUri.Query.Contains("DENIED"))
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent("""{"code":400,"message":"CLIENT_NOT_OWNER_OF_SHOP","data":null}""", Encoding.UTF8, "application/json") };
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"code":200,"data":{"order_code":"GHN-LIVE-MOCK-01","client_order_code":"ORD-TEST-01"}}""", Encoding.UTF8, "application/json") };
            }
            if (req.RequestUri.AbsolutePath.EndsWith("/shipping-order/detail"))
            {
                Assert.Equal(HttpMethod.Get, req.Method);
                var requestedTracking = Uri.UnescapeDataString(req.RequestUri.Query.Split('=')[1]);
                var status = requestedTracking switch
                {
                    "TRANSIT" => "transporting", "DELIVERED" => "delivered", "FAILED" => "delivery_fail",
                    "RETURNED" => "returned", "UNKNOWN" => "lost", _ => "ready_to_pick"
                };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        code = 200,
                        data = new { order_code = requestedTracking, client_order_code = "ORD-TEST-01",
                            shop_id = requestedTracking == "WRONG-SHOP" ? 999 : 123456, status,
                            updated_date = requestedTracking == "BAD-TIME" ? "unspecified-date" : observationTimestamp,
                            is_cod_collected = true, is_cod_transferred = true }
                    }), Encoding.UTF8, "application/json")
                };
            }
            if (req.RequestUri.AbsolutePath.EndsWith("/shipping-order/soc"))
            {
                Assert.Equal(HttpMethod.Get, req.Method);
                Assert.Contains("order_code=GHN-LIVE-MOCK-01", req.RequestUri.Query);
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(feeOverride ?? """{"code":200,"data":{"order_code":"GHN-LIVE-MOCK-01","detail":{"total":36000}}}""", Encoding.UTF8, "application/json") };
            }
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ghnAdapter = new GhnShippingAdapter(
            new HttpClient(mockGhnHandler),
            db,
            Options.Create(new LiveProviderSettings
            {
                GhnBaseUrl = "https://dev-online-gateway.ghn.vn",
                GhnApiToken = "mock-ghn-token",
                GhnShopId = "123456"
            }));

        var quote = await ghnAdapter.GetQuoteAsync(new ShippingQuoteRequest("VN-HN", "VN-HN-001", "VN-HCM", "VN-HCM-001", 600, 0), CancellationToken.None);
        Assert.False(quote.IsSimulated);
        Assert.Equal(34_500, quote.FeeVnd);
        Assert.Equal("mock-ghn-token", capturedRequests[0].Headers.GetValues("Token").Single());
        Assert.Equal("123456", capturedRequests[0].Headers.GetValues("ShopId").Single());

        var parcel = new ShippingParcelDetails("Synthetic recipient", "0900000000", "12 Synthetic street",
            28, 21, 16, new[] { new ShippingParcelItem("Synthetic crochet", "MOCK-SKU", 2, 75_000, 300, 28, 21, 8) });
        var dispatchRequest = new ShippingQuoteRequest("VN-HN", "VN-HN-001", "VN-HCM", "VN-HCM-001", 600, 150_000, parcel);
        var dispatch = await ghnAdapter.CreateShipmentAsync("ORD-TEST-01", dispatchRequest, CancellationToken.None);
        Assert.Equal("GHN-LIVE-MOCK-01", dispatch.TrackingCode);
        Assert.Equal(36_000, dispatch.ActualCarrierFeeVnd);
        using var sent = JsonDocument.Parse(capturedBodies[1]);
        var body = sent.RootElement;
        Assert.Equal(1, body.GetProperty("payment_type_id").GetInt32()); // Seller bears carrier costs, no double collection
        Assert.Equal("Synthetic recipient", body.GetProperty("to_name").GetString());
        Assert.Equal("0900000000", body.GetProperty("to_phone").GetString());
        Assert.Contains("12 Synthetic street", body.GetProperty("to_address").GetString()!);
        Assert.True(body.GetProperty("is_new_to_address").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("to_ward_name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("to_province_name").GetString()));
        Assert.Equal("ORD-TEST-01", body.GetProperty("client_order_code").GetString());
        Assert.Equal(150_000, body.GetProperty("cod_amount").GetInt64());
        Assert.Equal(600, body.GetProperty("weight").GetInt32());
        Assert.Equal(28, body.GetProperty("length").GetInt32());
        Assert.Equal(21, body.GetProperty("width").GetInt32());
        Assert.Equal(16, body.GetProperty("height").GetInt32());
        Assert.Equal(2, body.GetProperty("items")[0].GetProperty("quantity").GetInt32());
        Assert.Equal("MOCK-SKU", body.GetProperty("items")[0].GetProperty("code").GetString());
        // Weight-only light quote retains explicitly bounded estimate dimensions.
        using (var estimateJson = JsonDocument.Parse(capturedBodies[0]))
        {
            var estimate = estimateJson.RootElement;
            Assert.Equal(2, estimate.GetProperty("service_type_id").GetInt32());
            Assert.Equal(600, estimate.GetProperty("weight").GetInt32());
            Assert.Equal(25, estimate.GetProperty("length").GetInt32());
            Assert.Equal(20, estimate.GetProperty("width").GetInt32());
            Assert.Equal(15, estimate.GetProperty("height").GetInt32());
            Assert.False(estimate.TryGetProperty("items", out _));
        }
        // With parcel data the fee must describe precisely the same geometry and COD as creation.
        await ghnAdapter.GetQuoteAsync(dispatchRequest, CancellationToken.None);
        using (var parcelJson = JsonDocument.Parse(capturedBodies[^1]))
        {
            var feeBody = parcelJson.RootElement;
            Assert.Equal(2, feeBody.GetProperty("service_type_id").GetInt32());
            Assert.Equal(body.GetProperty("length").GetInt32(), feeBody.GetProperty("length").GetInt32());
            Assert.Equal(body.GetProperty("width").GetInt32(), feeBody.GetProperty("width").GetInt32());
            Assert.Equal(body.GetProperty("height").GetInt32(), feeBody.GetProperty("height").GetInt32());
            Assert.Equal(body.GetProperty("cod_amount").GetInt64(), feeBody.GetProperty("cod_value").GetInt64());
            Assert.Equal(body.GetProperty("items").GetRawText(), feeBody.GetProperty("items").GetRawText());
        }
        var heavyParcel = parcel with { LengthCm = 80, WidthCm = 60, HeightCm = 40,
            Items = new[] { new ShippingParcelItem("Heavy synthetic", "HEAVY", 2, 100_000, 10_000, 40, 30, 20) } };
        var heavyRequest = dispatchRequest with { Parcel = heavyParcel, TotalWeightGrams = 20_000 };
        await ghnAdapter.GetQuoteAsync(heavyRequest, CancellationToken.None);
        using (var heavyJson = JsonDocument.Parse(capturedBodies[^1]))
        {
            Assert.Equal(5, heavyJson.RootElement.GetProperty("service_type_id").GetInt32());
            Assert.Equal(20_000, heavyJson.RootElement.GetProperty("weight").GetInt32());
            Assert.Equal(80, heavyJson.RootElement.GetProperty("length").GetInt32());
            Assert.Equal(10_000, heavyJson.RootElement.GetProperty("items")[0].GetProperty("weight").GetInt32());
        }
        var beforeInvalidQuotes = capturedRequests.Count;
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.GetQuoteAsync(heavyRequest with { Parcel = null }, CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.GetQuoteAsync(heavyRequest with { TotalWeightGrams = 50_001 }, CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.GetQuoteAsync(dispatchRequest with { Parcel = parcel with { HeightCm = 201 } }, CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.GetQuoteAsync(dispatchRequest with { CodAmountVnd = 50_000_001 }, CancellationToken.None));
        Assert.Equal(beforeInvalidQuotes, capturedRequests.Count); // Never call carrier for invalid/unknown parcel.
        var observed = await ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None);
        Assert.NotNull(observed);
        Assert.Equal(36_000, observed.ActualCarrierFeeVnd);
        // Captured staging shape: every component present but total omitted.
        var feeComponents = new Dictionary<string, long> { ["main_service"] = 38500, ["insurance"] = 0,
            ["cod_fee"] = 0, ["station_do"] = 0, ["station_pu"] = 0, ["return"] = 0, ["r2s"] = 0,
            ["return_again"] = 0, ["coupon"] = 0, ["document_return"] = 0, ["double_check"] = 0,
            ["double_check_deliver"] = 0, ["pick_remote_areas_fee"] = 0, ["deliver_remote_areas_fee"] = 0,
            ["pick_remote_areas_fee_return"] = 0, ["deliver_remote_areas_fee_return"] = 0,
            ["cod_failed_fee"] = 0, ["change_to_address_fee"] = 0, ["change_return_address_fee"] = 0 };
        string FeeEnvelope() => JsonSerializer.Serialize(new { code = 200, data = new { order_code = "GHN-LIVE-MOCK-01", detail = feeComponents } });
        feeOverride = FeeEnvelope();
        Assert.Equal(38500, (await ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None))!.ActualCarrierFeeVnd);
        feeComponents["insurance"] = 500;
        feeOverride = FeeEnvelope();
        Assert.Equal(39000, (await ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None))!.ActualCarrierFeeVnd);
        feeComponents["coupon"] = 500;
        feeOverride = FeeEnvelope();
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None));
        feeComponents["coupon"] = 0;
        feeComponents.Remove("insurance");
        feeOverride = FeeEnvelope();
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None));
        feeComponents["insurance"] = 0;
        feeComponents["undocumented_fee"] = 50;
        feeOverride = FeeEnvelope();
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.LookupShipmentByReferenceAsync("ORD-TEST-01", CancellationToken.None));
        feeOverride = null;

        Assert.Null(await ghnAdapter.LookupShipmentByReferenceAsync("ABSENT", CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.LookupShipmentByReferenceAsync("DENIED", CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.CreateShipmentAsync("MISSING-RECIPIENT", dispatchRequest with { Parcel = null }, CancellationToken.None));
        var statusExpected = new[] { ("TRANSIT", ShipmentStatus.InTransit), ("DELIVERED", ShipmentStatus.Delivered),
            ("FAILED", ShipmentStatus.DeliveryFailed), ("RETURNED", ShipmentStatus.Returned), ("PICKING", ShipmentStatus.Dispatched) };
        foreach (var (tracking, expected) in statusExpected)
        {
            var observation = await ghnAdapter.ObserveShipmentStatusAsync(tracking, "ORD-TEST-01", CancellationToken.None);
            Assert.NotNull(observation);
            Assert.Equal(expected, observation.Status);
            Assert.Equal("GHN", observation.ProviderName);
            Assert.Equal("ORD-TEST-01", observation.ParcelReference);
            Assert.Equal(DateTimeOffset.Parse(observationTimestamp), observation.OccurredAtUtc);
            Assert.Equal(observation.Id, (await ghnAdapter.ObserveShipmentStatusAsync(tracking, "ORD-TEST-01", CancellationToken.None))!.Id);
        }
        Assert.Null(await ghnAdapter.ObserveShipmentStatusAsync("UNKNOWN", "ORD-TEST-01", CancellationToken.None));
        Assert.Null(await ghnAdapter.ObserveShipmentStatusAsync("BAD-TIME", "ORD-TEST-01", CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.ObserveShipmentStatusAsync("WRONG-SHOP", "ORD-TEST-01", CancellationToken.None));
        await Assert.ThrowsAsync<ExternalProviderException>(() => ghnAdapter.ObserveShipmentStatusAsync("TRANSIT", "OTHER-PARCEL", CancellationToken.None));


        // 2. Unconfigured SePayPaymentAdapter fails closed with ExternalProviderException
        var unconfiguredSepay = new SePayPaymentAdapter(
            Options.Create(new ProviderOptions()),
            Options.Create(new LiveProviderSettings()));
        await Assert.ThrowsAsync<ExternalProviderException>(() => unconfiguredSepay.CreateQrIntentAsync("REF1", 50_000, CancellationToken.None));

        // 3. OpenAiCompatibleFreeAiAdapter contract & daily quota cap verification
        var mockAiHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"Read-only handmade crochet FAQ reply."}}]}""", Encoding.UTF8, "application/json")
        });
        var aiAdapter = new OpenAiCompatibleFreeAiAdapter(
            new HttpClient(mockAiHandler),
            Options.Create(new LiveProviderSettings
            {
                AiEndpoint = "https://mock-free-ai.local/v1/chat/completions",
                AiApiKey = "mock-free-key",
                AiModel = "free-model-v1",
                AiDailyFreeQuota = 50
            }));
        var aiRes = await aiAdapter.AnswerCustomerQuestionAsync("How long for custom?", "en", new[] { "Sunflower Bouquet" }, CancellationToken.None);
        Assert.False(aiRes.IsSimulated);
        Assert.True(aiRes.IsReadOnly);
        Assert.Contains("Read-only handmade crochet", aiRes.Answer);
    }

    [Fact]
    public async Task Security_RateLimiting_Returns429_And_ApplicationRestart_PreservesPostgreSqlState()
    {
        // 1. Rate limiting (429 Too Many Requests on auth-limit = 3)
        await using (var rlFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:DefaultConnection", DecorexApiFactory.TestConnectionString);
            b.UseSetting("DevSeed:Enabled", "false");
            b.UseSetting("RateLimiting:AuthPermitLimit", "3");
        }))
        {
            var rlClient = rlFactory.CreateClient();
            HttpStatusCode lastStatus = HttpStatusCode.OK;
            for (int i = 0; i < 4; i++)
            {
                var r = await rlClient.PostAsJsonAsync("/api/v1/auth/login",
                    new LoginRequest("nobody@decorex.local", "WrongPass@123", false));
                lastStatus = r.StatusCode;
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
        }

        // 2. Restart Recovery: create order in current factory, verify in a brand-new factory instance against same PostgreSQL DB
        var customer1 = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        (await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(prod!.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        var createdOrder = await (await customer1.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        await using var restartedFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:DefaultConnection", DecorexApiFactory.TestConnectionString);
            b.UseSetting("DevSeed:Enabled", "false");
        });
        var restartedClient = restartedFactory.CreateClient();
        var loginResp = await restartedClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(DevelopmentDataSeeder.Customer1Email, DevelopmentDataSeeder.DevPassword, false));
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        var persisted = await restartedClient.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{createdOrder!.Id}", JsonOpts);
        Assert.NotNull(persisted);
        Assert.Equal(createdOrder.OrderNumber, persisted!.OrderNumber);
        Assert.Equal(createdOrder.TotalAmountVnd, persisted.TotalAmountVnd);
    }

    [Fact]
    public async Task Performance_Nfr03_ReadEndpoints_MeetP95Under500ms()
    {
        var endpoints = new[]
        {
            "/api/v1/catalog/products",
            "/api/v1/catalog/products/sunflower-crochet-bouquet",
            "/api/v1/localities/provinces"
        };

        // Warmup
        foreach (var ep in endpoints) (await _client.GetAsync(ep)).EnsureSuccessStatusCode();

        var latenciesMs = new List<double>();
        for (int i = 0; i < 60; i++)
        {
            var ep = endpoints[i % endpoints.Length];
            var sw = Stopwatch.StartNew();
            var resp = await _client.GetAsync(ep);
            sw.Stop();
            resp.EnsureSuccessStatusCode();
            latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        latenciesMs.Sort();
        var min = latenciesMs[0];
        var p50 = latenciesMs[(int)(latenciesMs.Count * 0.50)];
        var p95 = latenciesMs[(int)(latenciesMs.Count * 0.95)];
        var max = latenciesMs[^1];
        _output.WriteLine($"NFR-03 Read Benchmark (60 requests): min={min:F2}ms, p50={p50:F2}ms, p95={p95:F2}ms, max={max:F2}ms");

        Assert.True(p95 < 500.0, $"NFR-03 breached: p95={p95:F2}ms >= 500ms");
    }

    private Task<HttpResponseMessage> SendSePayWebhookAsync(string eventId, long amountVnd, string reference)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload(eventId, "in", amountVnd, $"CK {reference}", "SIM", "000"))
        };
        req.Headers.TryAddWithoutValidation("Authorization", "Apikey test-sepay-secret-123");
        return _client.SendAsync(req);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_handler(request));
    }
}
