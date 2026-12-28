using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Services;
using Microsoft.AspNetCore.TestHost;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Decorex.Tests;

public sealed class DecorexApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly HashSet<string> AllowedDisposableDatabases = new(StringComparer.OrdinalIgnoreCase)
    {
        "decorex_test",
        "decorex_empty_test",
        "decorex_restore_drill",
        "decorex_migration_test"
    };

    private static readonly HashSet<string> AllowedTestHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "127.0.0.1",
        "localhost"
    };

    private readonly SemaphoreSlim _resetGate = new(1, 1);

    public static string TestConnectionString =>
        Environment.GetEnvironmentVariable("DECOREX_TEST_CONNECTION")
        ?? "Host=127.0.0.1;Port=55440;Database=decorex_test;Username=postgres;Password=postgres_dev_only";

    public static void EnsureDisposableTestDatabaseOrThrow(string connectionString)
    {
        var csb = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(csb.Host) || !AllowedTestHosts.Contains(csb.Host))
        {
            throw new InvalidOperationException($"REFUSED: Test database reset blocked for non-local host '{csb.Host}'.");
        }
        if (string.IsNullOrWhiteSpace(csb.Database) || !AllowedDisposableDatabases.Contains(csb.Database))
        {
            throw new InvalidOperationException($"REFUSED: Test database reset blocked for non-allowlisted database '{csb.Database}'.");
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        EnsureDisposableTestDatabaseOrThrow(TestConnectionString);
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", TestConnectionString);
        builder.UseSetting("DevSeed:Enabled", "false");
        // Ordinary integration tests invoke maintenance explicitly; do not let the wall-clock worker race them.
        builder.ConfigureTestServices(services =>
        {
            foreach (var registration in services.Where(s => s.ServiceType == typeof(IHostedService)
                && s.ImplementationType == typeof(OperationalBackgroundWorker)).ToList())
                services.Remove(registration);
        });
        builder.UseSetting("Swagger:Enabled", "true");
        builder.UseSetting("Providers:PaymentMode", "LocalSimulation");
        builder.UseSetting("Providers:ShippingMode", "LocalSimulation");
        builder.UseSetting("Providers:EmailMode", "LocalSimulation");
        builder.UseSetting("Providers:AiMode", "LocalSimulation");
        builder.UseSetting("Providers:SePayWebhookSecret", "test-sepay-secret-123");
        builder.UseSetting("RateLimiting:AuthPermitLimit", "500");
    }

    public async Task InitializeAsync()
    {
        EnsureDisposableTestDatabaseOrThrow(TestConnectionString);
        // Delete the allowlisted disposable DB before booting the host. Startup applies migrations;
        // migrating a stale prior test fixture first is wrong and can fail before EnsureDeletedAsync runs.
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(TestConnectionString);
        var disposableName = connection.Database!;
        connection.Database = "postgres";
        connection.Pooling = false;
        await using (var admin = new Npgsql.NpgsqlConnection(connection.ConnectionString))
        {
            await admin.OpenAsync();
            await using var cmd = admin.CreateCommand();
            // Name is an exact local allowlist entry validated above, not an arbitrary external DB identifier.
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{disposableName}\" WITH (FORCE);";
            await cmd.ExecuteNonQueryAsync();
        }
        using var scope = Services.CreateScope();
        var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
        var seedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DevSeed:Enabled"] = "true" })
            .Build();
        await DevelopmentDataSeeder.SeedAsync(Services, env, seedConfig);
    }

    /// <summary>
    /// Deterministically resets the disposable test database, fault injector, external simulator store,
    /// and hub test hooks before each test so ZERO cross-test ordering dependency can occur.
    /// Keeps static official 34/3,321 locality tables and __EFMigrationsHistory intact for speed.
    /// </summary>
    public async Task ResetToCleanSeedAsync()
    {
        EnsureDisposableTestDatabaseOrThrow(TestConnectionString);
        await _resetGate.WaitAsync();
        try
        {
            Services.GetRequiredService<SimulationFaultInjector>().Reset();
            Services.GetRequiredService<ExternalSimulatorStore>().Reset();
            Services.GetRequiredService<Decorex.Api.Shared.Hubs.ActiveHubConnectionRegistry>().OnBeforeRegisterTestHook = null;

            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();

            var tables = new List<string>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT tablename FROM pg_tables
                    WHERE schemaname = 'public'
                      AND tablename NOT IN ('__EFMigrationsHistory', 'LocalityProvinces', 'LocalityWards')
                    ORDER BY tablename;";
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    tables.Add($"\"{reader.GetString(0)}\"");
                }
            }

            if (tables.Count > 0)
            {
                await using var trunc = conn.CreateCommand();
                trunc.CommandText = $"TRUNCATE TABLE {string.Join(", ", tables)} RESTART IDENTITY CASCADE;";
                await trunc.ExecuteNonQueryAsync();
            }

            var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
            var seedConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DevSeed:Enabled"] = "true" })
                .Build();
            await DevelopmentDataSeeder.SeedAsync(Services, env, seedConfig);
        }
        finally
        {
            _resetGate.Release();
        }
    }

    public new Task DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition("DecorexPostgres")]
public sealed class DecorexPostgresCollection : ICollectionFixture<DecorexApiFactory> { }

[Collection("DecorexPostgres")]
public sealed class BackendFoundationTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public BackendFoundationTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, IssueCookie: false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        Assert.NotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task HealthChecks_And_OpenApiDocument_Work()
    {
        var live = await _client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        var ready = await _client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var swagger = await _client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        var doc = await swagger.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/auth/login", doc);
        Assert.Contains("/api/v1/orders", doc);
        Assert.Contains("/api/v1/webhooks/sepay", doc);
    }

    [Fact]
    public async Task AuthorizationBoundaries_OwnerSellerCustomer_AreEnforcedServerSide()
    {
        var owner = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer2Email);

        // 1. Owner CANNOT mutate Seller StoreSettings (ADR-08)
        var settings = await owner.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings", JsonOpts);
        Assert.NotNull(settings);
        var ownerEditSettings = await owner.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
            settings!.StoreNameVi, settings.StoreNameEn, settings.ContactPhone, settings.ContactEmail,
            settings.PickupAddressLine, settings.PickupProvinceCode, settings.PickupWardCode,
            false, true, 2_000_000, 0, 30, 50, 25, false, true, true));
        Assert.Equal(HttpStatusCode.Forbidden, ownerEditSettings.StatusCode);

        // 2. Seller CANNOT view Owner audit log or list/invite Sellers
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync("/api/v1/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync("/api/v1/owner/sellers")).StatusCode);

        // 3. Owner CAN view audit log & analytics
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/analytics/summary")).StatusCode);

        // 4. Policy AuthorityScope enforcement: Owner cannot edit SellerCommercial; Seller cannot edit OwnerLegal
        var ownerEditCommercial = await owner.PutAsJsonAsync("/api/v1/policies/return-and-refund",
            new UpdatePolicyRequest("Test", "Test", "Body", "Body", false));
        Assert.Equal(HttpStatusCode.Forbidden, ownerEditCommercial.StatusCode);

        var sellerEditLegal = await seller.PutAsJsonAsync("/api/v1/policies/privacy-policy",
            new UpdatePolicyRequest("Test", "Test", "Body", "Body", false));
        Assert.Equal(HttpStatusCode.Forbidden, sellerEditLegal.StatusCode);

        // 5. Private Custom Request isolation: Customer2 and Owner CANNOT read Customer1's custom request
        var c1Custom = await customer1.GetFromJsonAsync<List<CustomRequestDetailDto>>("/api/v1/custom-requests", JsonOpts);
        Assert.NotNull(c1Custom);
        Assert.NotEmpty(c1Custom!);
        var privateId = c1Custom[0].Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/custom-requests/{privateId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/custom-requests/{privateId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/custom-requests/{privateId}")).StatusCode);
    }

    [Fact]
    public async Task Localities_Validation_And_PrerequisiteMissing_Contract_Work()
    {
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);

        var provinces = await _client.GetFromJsonAsync<List<ProvinceDto>>("/api/v1/localities/provinces", JsonOpts);
        Assert.NotNull(provinces);
        Assert.Contains(provinces!, p => p.Code == "01");

        // Mismatched ward under wrong province -> 400 INVALID_LOCALITY
        var badAddr = await customer1.PostAsJsonAsync("/api/v1/addresses", new UpsertCustomerAddressRequest(
            "Test User", "0901234567", "VN-HN", "VN-HCM-001", "123 Street", false));
        Assert.Equal(HttpStatusCode.BadRequest, badAddr.StatusCode);
        var badBody = await badAddr.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_LOCALITY", badBody);

        // Checkout with non-existent address -> 409 PREREQUISITE_MISSING with remediationRoute
        var prereqResp = await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, prereqResp.StatusCode);
        var prereqBody = await prereqResp.Content.ReadAsStringAsync();
        Assert.Contains("PREREQUISITE_MISSING", prereqBody);
        Assert.Contains("/account/addresses", prereqBody);
    }

    [Fact]
    public async Task EndToEnd_MixedOrder_SePayWebhook_Q08ShippingVariance_Cod_Review_And_RefundCap()
    {
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);

        // 1. Fetch seeded stocked + backorder products and customer address
        var stockedProd = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var backorderProd = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/pastel-bunny-amigurumi", JsonOpts);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        Assert.NotNull(stockedProd);
        Assert.NotNull(backorderProd);
        Assert.NotEmpty(addresses!);

        var stockedVariant = stockedProd!.Variants[0];
        var backorderVariant = backorderProd!.Variants[0];
        Assert.Equal(ProductAvailabilityStatus.InStock, stockedVariant.AvailabilityStatus);
        Assert.Equal(ProductAvailabilityStatus.MadeToOrder, backorderVariant.AvailabilityStatus);

        // 2. Add both to cart (mixed cart!)
        await (await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(stockedVariant.Id, 1))).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        var cartResp = await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(backorderVariant.Id, 1));
        cartResp.EnsureSuccessStatusCode();
        var cart = await cartResp.Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        Assert.True(cart!.ContainsMixedAvailability);

        // 3. Place Split Delivery order with WELCOME30K voucher and COD remaining balance
        var orderResp = await customer1.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(
            addresses![0].Id,
            DeliveryMode: DeliveryMode.Split,
            VoucherCode: "WELCOME30K",
            PreferCodForRemainingBalance: true));
        Assert.Equal(HttpStatusCode.Created, orderResp.StatusCode);
        var order = await orderResp.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.NotNull(order);
        Assert.Equal(DeliveryMode.Split, order!.DeliveryMode);
        Assert.Equal(2, order.Shipments.Count);
        Assert.Equal(30_000, order.VoucherDiscountVnd);
        Assert.Equal(30_000, order.Items.Sum(i => i.AllocatedDiscountVnd)); // Exact integer-VND largest-remainder sum!

        var depositOb = order.Obligations.First(o => o.Type != ObligationType.CodBalance);

        // 4. SePay Webhook: invalid key -> 401
        var badWebhook = await _client.PostAsJsonAsync("/api/v1/webhooks/sepay",
            new SePayWebhookPayload($"EVT-BAD-{Guid.NewGuid():N}", "in", depositOb.AmountVnd, depositOb.PaymentReference, "SIM", "000"));
        Assert.Equal(HttpStatusCode.Unauthorized, badWebhook.StatusCode);

        // 5. SePay Webhook: valid key -> settles deposit & confirms order
        var eventId = $"SEPAY-{Guid.NewGuid():N}";
        using var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload(eventId, "in", depositOb.AmountVnd, $"CK {depositOb.PaymentReference}", "SIM", "000"))
        };
        validReq.Headers.TryAddWithoutValidation("Authorization", "Apikey test-sepay-secret-123");
        var webhookResp = await _client.SendAsync(validReq);
        webhookResp.EnsureSuccessStatusCode();
        var webhookResult = await webhookResp.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.True(webhookResult!.Accepted);
        Assert.False(webhookResult.DuplicateIgnored);
        Assert.Equal(order.Id, webhookResult.MatchedOrderId);

        // 6. Duplicate SePay Webhook -> idempotent ignore!
        using var dupReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload(eventId, "in", depositOb.AmountVnd, $"CK {depositOb.PaymentReference}", "SIM", "000"))
        };
        dupReq.Headers.TryAddWithoutValidation("Authorization", "Apikey test-sepay-secret-123");
        var dupResp = await _client.SendAsync(dupReq);
        dupResp.EnsureSuccessStatusCode();
        var dupResult = await dupResp.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.True(dupResult!.DuplicateIgnored);

        // 7. Unmatched SePay Webhook -> preserved for reconciliation!
        using var unmatchedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload($"UNM-{Guid.NewGuid():N}", "in", 99_000, "UNKNOWN REF 999", "SIM", "000"))
        };
        unmatchedReq.Headers.TryAddWithoutValidation("Authorization", "Apikey test-sepay-secret-123");
        var unmatchedResp = await _client.SendAsync(unmatchedReq);
        unmatchedResp.EnsureSuccessStatusCode();
        var unmatchedResult = await unmatchedResp.Content.ReadFromJsonAsync<WebhookProcessingResult>(JsonOpts);
        Assert.Equal("PreservedAsUnmatched", unmatchedResult!.Status);

        // 8. Seller dispatches shipments; test Q08 Seller-absorbed shipping variance (+10,000 VND actual > agreed)
        var ship1 = order.Shipments[0];
        var dispatch1Resp = await seller.PostAsJsonAsync($"/api/v1/shipments/{ship1.Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, ActualCarrierFeeVnd: ship1.AgreedCustomerFeeVnd + 10_000));
        dispatch1Resp.EnsureSuccessStatusCode();
        var dispatched1 = await dispatch1Resp.Content.ReadFromJsonAsync<ShipmentDto>(JsonOpts);
        Assert.Equal(10_000, dispatched1!.SellerVarianceVnd);
        Assert.Equal(ship1.AgreedCustomerFeeVnd, dispatched1.AgreedCustomerFeeVnd); // Customer fee untouched!
        var customerProjection = (await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        var privateFee = customerProjection.Shipments.Single(s => s.Id == ship1.Id);
        Assert.Null(privateFee.ActualCarrierFeeVnd);
        Assert.Null(privateFee.SellerVarianceVnd);
        var sellerProjection = (await seller.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        Assert.Equal(10_000, sellerProjection.Shipments.Single(s => s.Id == ship1.Id).SellerVarianceVnd);

        var ship2 = order.Shipments[1];
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();

        // 9. Mark delivered -> Record verified COD collection & remittance (FR-20) -> Customer confirms receipt (Q09) -> Completed
        (await seller.PostAsync($"/api/v1/shipments/{ship1.Id}/delivered", null)).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{ship2.Id}/delivered", null)).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/cod-collection", new RecordCodCollectionRequest(ship2.CodExpectedVnd, "GHN-POD-01"))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship2.Id}/cod-remittance", new RecordCodRemittanceRequest(ship2.CodExpectedVnd, "VCB-REM-01"))).EnsureSuccessStatusCode();
        (await customer1.PostAsync($"/api/v1/shipments/{ship1.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();
        (await customer1.PostAsync($"/api/v1/shipments/{ship2.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();

        // 10. Verified Review + Seller Reply
        var revResp = await customer1.PostAsJsonAsync("/api/v1/reviews",
            new CreateReviewRequest(stockedProd.Id, order.Id, 5, "Hoa len rất đẹp và tỉ mỉ!", IsAnonymous: true, AllowPublicCustomPhoto: false));
        Assert.Equal(HttpStatusCode.Created, revResp.StatusCode);
        var rev = await revResp.Content.ReadFromJsonAsync<ProductReviewDto>(JsonOpts);
        Assert.Contains("***", rev!.AuthorDisplayName);
        (await seller.PostAsJsonAsync($"/api/v1/reviews/{rev.Id}/reply", new SellerReplyReviewRequest("Cảm ơn bạn đã ủng hộ tiệm!"))).EnsureSuccessStatusCode();

        // 11. After-Sales Case + Inspection-Gated Restock + Refund Cap Guard
        var missingLine = await customer1.PostAsJsonAsync("/api/v1/after-sales/cases", new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Return, "Missing line"));
        Assert.Equal(HttpStatusCode.BadRequest, missingLine.StatusCode);
        Assert.Contains("ITEM_QUANTITY_REQUIRED", await missingLine.Content.ReadAsStringAsync());
        var caseResp = await customer1.PostAsJsonAsync("/api/v1/after-sales/cases",
            new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Return, "Minor yarn pull", order.Items.First(i => i.VariantId == stockedVariant.Id).Id, 1));
        Assert.Equal(HttpStatusCode.Created, caseResp.StatusCode);
        var afterSales = await caseResp.Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        var duplicateReturn = await customer1.PostAsJsonAsync("/api/v1/after-sales/cases", new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Return, "Duplicate quantity", afterSales!.OrderItemId, 1));
        Assert.Equal(HttpStatusCode.Conflict, duplicateReturn.StatusCode);
        Assert.Contains("EXCEEDS_REMAINING_ITEM_QTY", await duplicateReturn.Content.ReadAsStringAsync());


        var resolveResp = await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{afterSales!.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Resolved, InspectionPassed: true, RestoreStockIfEligible: true, "Approved partial refund"));
        resolveResp.EnsureSuccessStatusCode();

        // Refund exceeding paid balance -> 400 REFUND_EXCEEDS_PAID_BALANCE
        var overRefund = await seller.PostAsJsonAsync("/api/v1/refunds",
            new CreateRefundRequest(order.Id, afterSales.Id, $"OVER-{Guid.NewGuid():N}", 50_000_000));
        Assert.Equal(HttpStatusCode.BadRequest, overRefund.StatusCode);
        Assert.Contains("REFUND_EXCEEDS_PAID_BALANCE", await overRefund.Content.ReadAsStringAsync());

        var lineCredit = order.Items.Single(i => i.Id == afterSales.OrderItemId).NetLineTotalVnd;
        var excessiveCaseRefund = await seller.PostAsJsonAsync("/api/v1/refunds",
            new CreateRefundRequest(order.Id, afterSales.Id, $"OVER-LINE-{Guid.NewGuid():N}", lineCredit + 1));
        Assert.Equal(HttpStatusCode.Conflict, excessiveCaseRefund.StatusCode);
        Assert.Contains("REFUND_EXCEEDS_CASE_CREDIT", await excessiveCaseRefund.Content.ReadAsStringAsync());

        // Valid partial refund + idempotent replay
        var idemKey = $"REF-{Guid.NewGuid():N}";
        var ref1 = await seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(order.Id, afterSales.Id, idemKey, 50_000));
        Assert.Equal(HttpStatusCode.Created, ref1.StatusCode);
        var ref1Dto = await ref1.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts);

        var ref2 = await seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(order.Id, afterSales.Id, idemKey, 50_000));
        Assert.Equal(HttpStatusCode.Created, ref2.StatusCode);
        var ref2Dto = await ref2.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts);
        Assert.Equal(ref1Dto!.Id, ref2Dto!.Id); // Exact same record, zero duplicate refund!
    }

    [Fact]
    public async Task CustomDesignFlow_CommercializationConsent_And_Q04ShippingAdjustment_Work()
    {
        var customer2 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer2Email);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);

        var reqResp = await customer2.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Custom Crochet Corgi", "20cm corgi with scarf", 700_000, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20))));
        Assert.Equal(HttpStatusCode.Created, reqResp.StatusCode);
        var customReq = await reqResp.Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);

        // Design proposal & approval
        var revResp = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{customReq!.Id}/revisions",
            new ProposeDesignRevisionRequest("Sketch v1 with caramel yarn", null));
        revResp.EnsureSuccessStatusCode();
        var rev = await revResp.Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer2.PostAsync($"/api/v1/custom-requests/{customReq.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();

        // Quote & acceptance
        var quoteResp = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{customReq.Id}/quotes",
            new CreateCustomQuoteRequest(680_000, 35_000, 300_000, 10, 7));
        quoteResp.EnsureSuccessStatusCode();
        var quote = await quoteResp.Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer2.PostAsync($"/api/v1/custom-requests/{customReq.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();

        // Separate commercialization consent (customer declines)
        (await seller.PostAsync($"/api/v1/custom-requests/{customReq.Id}/commercialization-consent/request", null)).EnsureSuccessStatusCode();
        var consentResp = await customer2.PostAsJsonAsync($"/api/v1/custom-requests/{customReq.Id}/commercialization-consent/respond",
            new CommercializationConsentRequest(Granted: false, "Keep private"));
        consentResp.EnsureSuccessStatusCode();
        var afterConsent = await consentResp.Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        Assert.Equal(false, afterConsent!.CustomerGrantedCommercialization);

        // Place order from accepted custom quote + Q04 custom shipping increase requires approval
        var addresses = await customer2.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var orderResp = await customer2.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(
            addresses![0].Id, AcceptedCustomRequestId: customReq.Id));
        Assert.Equal(HttpStatusCode.Created, orderResp.StatusCode);
        var order = await orderResp.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        var adjResp = await seller.PostAsJsonAsync($"/api/v1/orders/{order!.Id}/shipping-adjustments",
            new ProposeCustomShippingAdjustmentRequest(50_000, "Bulky gift box volumetric weight"));
        adjResp.EnsureSuccessStatusCode();
        var adjOb = await adjResp.Content.ReadFromJsonAsync<PaymentObligationDto>(JsonOpts);
        Assert.Equal(ObligationStatus.AwaitingCustomerApproval, adjOb!.Status);
        // Unconfirmed quote shipping is not in the original order total or a payable QR.
        Assert.Equal(0, order.AgreedShippingFeeVnd);
        Assert.Equal(35_000, order.UnconfirmedShippingEstimateVnd);
        Assert.Equal(50_000, adjOb.AmountVnd);
        Assert.Null(adjOb.QrCodePayload);
        Assert.Equal(order.SubtotalVnd - order.VoucherDiscountVnd, order.TotalAmountVnd);

        var approveAdj = await customer2.PostAsync($"/api/v1/orders/{order.Id}/shipping-adjustments/{adjOb.Id}/approve", null);
        approveAdj.EnsureSuccessStatusCode();
        var updatedOrder = await customer2.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(50_000, updatedOrder!.AgreedShippingFeeVnd);
    }

    [Fact]
    public async Task ExternalProviderFailure_Returns503_And_AiIsReadOnly_And_ProductionGuardBlocksMocks()
    {
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var stockedProd = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(stockedProd!.Variants[0].Id, 1));

        // 1. Inject shipping outage -> 503 EXTERNAL_PROVIDER_UNAVAILABLE
        var faults = _factory.Services.GetRequiredService<SimulationFaultInjector>();
        try
        {
            faults.FailShipping = true;
            var failResp = await customer1.PostAsJsonAsync("/api/v1/checkout/preview", new CheckoutPreviewRequest(addresses![0].Id));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failResp.StatusCode);
            Assert.Contains("EXTERNAL_PROVIDER_UNAVAILABLE", await failResp.Content.ReadAsStringAsync());
        }
        finally
        {
            faults.Reset();
        }

        // 2. AI Support is read-only & clearly marked simulated
        var aiResp = await _client.PostAsJsonAsync("/api/v1/ai/ask", new AiSupportQueryRequest("Shop có hoa tốt nghiệp không?", "vi"));
        aiResp.EnsureSuccessStatusCode();
        var ai = await aiResp.Content.ReadFromJsonAsync<AiSupportQueryResponse>(JsonOpts);
        Assert.True(ai!.IsReadOnly);
        Assert.True(ai.IsSimulated);

        // 3. ProductionSafetyGuard blocks LocalSimulation and DevSeed in Production
        var prodConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["Providers:PaymentMode"] = "LocalSimulation"
            })
            .Build();
        var fakeProdEnv = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(fakeProdEnv, prodConfig));
    }

    [Fact]
    public async Task Onboarding_SellerInvite_LockUnlock_Cms_Notifications_Membership_And_Leaderboard_Work()
    {
        var owner = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);

        // 1. Onboarding checklists for all 3 roles
        var cChecklist = await customer1.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        var sChecklist = await seller.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        var oChecklist = await owner.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        Assert.True(cChecklist!.Completed);
        Assert.True(sChecklist!.Completed);
        Assert.True(oChecklist!.Completed);

        // 2. Owner invites a new Seller -> Seller accepts -> Owner locks -> login blocked (401)
        var newSellerEmail = $"seller-{Guid.NewGuid():N}@decorex.local";
        var invResp = await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite", new InviteSellerRequest(newSellerEmail, "Invited Seller"));
        Assert.Equal(HttpStatusCode.Created, invResp.StatusCode);
        var inv = await invResp.Content.ReadFromJsonAsync<InviteSellerResponse>(JsonOpts);

        var acceptResp = await _client.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation",
            new AcceptSellerInvitationRequest(newSellerEmail, inv!.InvitationToken!, "SellerPass@123"));
        acceptResp.EnsureSuccessStatusCode();
        var accepted = await acceptResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        Assert.Contains("Seller", accepted!.User.Roles);

        (await owner.PostAsync($"/api/v1/owner/sellers/{accepted.User.Id}/lock", null)).EnsureSuccessStatusCode();
        var lockedLogin = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(newSellerEmail, "SellerPass@123", false));
        Assert.Equal(HttpStatusCode.Unauthorized, lockedLogin.StatusCode);

        // 3. CMS blocks, Notifications, Membership & Leaderboard
        var cms = await _client.GetFromJsonAsync<List<CmsBlockDto>>("/api/v1/cms/blocks", JsonOpts);
        Assert.NotEmpty(cms!);

        var notifications = await customer1.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts);
        Assert.NotEmpty(notifications!);
        (await customer1.PostAsync($"/api/v1/notifications/{notifications![0].Id}/read", null)).EnsureSuccessStatusCode();

        var membership = await customer1.GetFromJsonAsync<MembershipSummaryDto>("/api/v1/membership/me", JsonOpts);
        Assert.NotNull(membership);

        var leaderboard = await _client.GetFromJsonAsync<List<LeaderboardEntryDto>>("/api/v1/leaderboard", JsonOpts);
        Assert.NotNull(leaderboard);
    }

    [Fact]
    public async Task PrivateMediaGateway_EnforcesResourceIsolation_PerAdr06()
    {
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer2Email);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);
        var owner = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.OwnerEmail);

        // Customer1 uploads a private custom-design reference image
        using var form = new MultipartFormDataContent();
        var fileBytes = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        fileBytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileBytes, "file", "pet-reference.png");
        form.Add(new StringContent("PrivateCustomRequest"), "scope");

        var uploadResp = await customer1.PostAsync("/api/v1/media", form);
        Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
        var uploaded = await uploadResp.Content.ReadFromJsonAsync<Decorex.Api.Controllers.MediaAssetDto>(JsonOpts);
        Assert.NotNull(uploaded);

        // Owning Customer1 & Seller CAN download (200)
        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync(uploaded!.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync(uploaded.DownloadUrl)).StatusCode);

        // Unauthenticated Guest -> 401; Customer2 & Owner -> 403 (strict ADR-06 + ADR-08 isolation)
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(uploaded.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync(uploaded.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(uploaded.DownloadUrl)).StatusCode);

        // Spoofed Content-Type (plain text claiming to be image/png) -> 400 INVALID_FILE_SIGNATURE
        using var spoofForm = new MultipartFormDataContent();
        var spoofBytes = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("NOT_A_REAL_PNG_FILE"));
        spoofBytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        spoofForm.Add(spoofBytes, "file", "fake.png");
        var spoofResp = await customer1.PostAsync("/api/v1/media", spoofForm);
        Assert.Equal(HttpStatusCode.BadRequest, spoofResp.StatusCode);
        Assert.Contains("INVALID_FILE_SIGNATURE", await spoofResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SecurityAndOperations_JwtRevocation_UnmatchedReconciliation_VoucherTier_ConfigNonRetroactivity_And_Maintenance()
    {
        var owner = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.Customer1Email);

        // 1. Immediate JWT revocation when Owner locks a Seller (existing JWT rejected with 401!)
        var email = $"revoke-{Guid.NewGuid():N}@decorex.local";
        var inv = await (await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite", new InviteSellerRequest(email, "Revoke Test")))
            .Content.ReadFromJsonAsync<InviteSellerResponse>(JsonOpts);
        var accepted = await (await _client.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation",
            new AcceptSellerInvitationRequest(email, inv!.InvitationToken!, "SellerPass@123")))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);

        var tempSellerClient = _factory.CreateClient();
        tempSellerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accepted!.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await tempSellerClient.GetAsync("/api/v1/auth/me")).StatusCode);

        (await owner.PostAsync($"/api/v1/owner/sellers/{accepted.User.Id}/lock", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await tempSellerClient.GetAsync("/api/v1/auth/me")).StatusCode);

        // 2. Voucher RequiredTierCode enforcement (GOLD voucher rejected for non-GOLD customer)
        var goldVoucherCode = $"GOLD{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var createVResp = await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            goldVoucherCode, "Ưu đãi Vàng", "Gold Only", VoucherDiscountType.FixedVnd, 50_000, null, 100_000, 10, "GOLD",
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)));
        Assert.Equal(HttpStatusCode.Created, createVResp.StatusCode);

        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var stockedProd = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(stockedProd!.Variants[0].Id, 1));
        var tierFail = await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(addresses![0].Id, VoucherCode: goldVoucherCode));
        Assert.Equal(HttpStatusCode.BadRequest, tierFail.StatusCode);
        Assert.Contains("VOUCHER_TIER_REQUIRED", await tierFail.Content.ReadAsStringAsync());

        // 3. Unmatched payment appears in Seller Action Center & can be reconciled to an order
        var orderResp = await customer1.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses[0].Id));
        Assert.Equal(HttpStatusCode.Created, orderResp.StatusCode);
        var pendingOrder = await orderResp.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        using var unmReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload($"UNM-REC-{Guid.NewGuid():N}", "in", pendingOrder!.TotalAmountVnd, "TYPO REF", "SIM", "000"))
        };
        unmReq.Headers.TryAddWithoutValidation("Authorization", "Apikey test-sepay-secret-123");
        (await _client.SendAsync(unmReq)).EnsureSuccessStatusCode();

        var actionCenter = await seller.GetFromJsonAsync<Decorex.Api.Services.SellerActionCenterDto>("/api/v1/seller/action-center", JsonOpts);
        Assert.True(actionCenter!.UnmatchedPaymentsCount >= 1);

        var unmatchedList = await seller.GetFromJsonAsync<List<Decorex.Api.Services.UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        var targetUnmatched = unmatchedList!.First(u => u.PaymentReference == "TYPO REF");
        var recResp = await seller.PostAsJsonAsync($"/api/v1/payments/transactions/{targetUnmatched.Id}/reconcile",
            new Decorex.Api.Services.ReconcilePaymentRequest(pendingOrder.Id, "Matched manually by Seller"));
        recResp.EnsureSuccessStatusCode();

        var afterRecOrder = await seller.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{pendingOrder.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, afterRecOrder!.Status);

        // 4. Maintenance sweep (expired reservations, Q05 auto-complete, outbox dispatch, monthly membership snapshots)
        var maintResp = await seller.PostAsync("/api/v1/operations/run-maintenance?autoCompleteDays=0", null);
        maintResp.EnsureSuccessStatusCode();
        var maint = await maintResp.Content.ReadFromJsonAsync<Decorex.Api.Services.MaintenanceRunSummaryDto>(JsonOpts);
        // The order is only Confirmed: it cannot earn qualifying spend before completion.
        Assert.Equal(0, maint!.MembershipSnapshotsUpdated);
        var now = DateTimeOffset.UtcNow;
        var (weekKey, monthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(now);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Explicit qualifying ledger from a different, completed transaction. Never rely on another test.
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = pendingOrder.CustomerId,
                SignedAmountVnd = 200_000,
                Reason = "Independent completed-order spend fixture",
                IdempotencyKey = $"maintenance-fixture:{Guid.NewGuid():N}",
                PeriodWeekKey = weekKey,
                PeriodMonthKey = monthKey,
                OccurredAtUtc = now
            });
            await db.SaveChangesAsync();
        }
        var withLedger = await seller.PostAsync($"/api/v1/operations/run-maintenance?yearMonth={monthKey}", null);
        withLedger.EnsureSuccessStatusCode();
        var updated = await withLedger.Content.ReadFromJsonAsync<MaintenanceRunSummaryDto>(JsonOpts);
        Assert.Equal(1, updated!.MembershipSnapshotsUpdated);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var snapshot = await db.MembershipSnapshots.SingleAsync(x => x.CustomerId == pendingOrder.CustomerId && x.YearMonth == monthKey);
            Assert.Equal(200_000L, snapshot.QualifyingNetSpendVnd);
        }

        // 5. Real SePayPaymentAdapter contract verification (no live credentials required)
        var sepayAdapter = new SePayPaymentAdapter(
            Microsoft.Extensions.Options.Options.Create(new ProviderOptions { SePayWebhookSecret = "my-secret" }),
            Microsoft.Extensions.Options.Options.Create(new LiveProviderSettings { SePayBankAccountNumber = "0123456789", SePayBankCode = "Vietcombank" }));
        var qr = await sepayAdapter.CreateQrIntentAsync("DEC123", 250_000, CancellationToken.None);
        Assert.False(qr.IsSimulated);
        Assert.Contains("https://qr.sepay.vn/img?acc=0123456789&bank=Vietcombank&amount=250000&des=DEC123", qr.QrCodePayload);
        Assert.True(sepayAdapter.VerifyWebhookSecret("Apikey my-secret"));
        Assert.False(sepayAdapter.VerifyWebhookSecret("Apikey wrong"));
    }

    [Fact]
    public async Task FrontendReadiness_CompleteWorkflows_WorkWithoutFrontendWorkarounds()
    {
        var seller = await CreateAuthenticatedClientAsync(DevelopmentDataSeeder.SellerEmail);

        // 1. Self-register fresh customer (with required policy acceptance + OTP) -> Forgot Password -> Reset Password -> Login with new password
        var email = $"fresh-{Guid.NewGuid():N}@decorex.local";
        var regPolicies = await _client.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        var acceptedPolicies = regPolicies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList();
        var regResp = await _client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "InitialPass@123", "Le Hoang Nam", "vi", acceptedPolicies));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regBody = await regResp.Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        (await _client.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email, regBody!.DevVerificationOtp!, false))).EnsureSuccessStatusCode();

        var forgotResp = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email));
        forgotResp.EnsureSuccessStatusCode();
        var forgot = await forgotResp.Content.ReadFromJsonAsync<ForgotPasswordResponse>(JsonOpts);
        Assert.True(forgot!.Dispatched);
        Assert.False(string.IsNullOrWhiteSpace(forgot.DevResetToken));

        (await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordRequest(email, forgot.DevResetToken!, "NewStrongPass@123"))).EnsureSuccessStatusCode();

        var freshCustomer = await CreateAuthenticatedClientAsync(email, "NewStrongPass@123");

        // 2. Add & Update Customer Address (two-tier Vietnam locality)
        var addrCreated = await (await freshCustomer.PostAsJsonAsync("/api/v1/addresses",
            new UpsertCustomerAddressRequest("Le Hoang Nam", "0933333333", "VN-HN", "VN-HN-001", "10 Trang Tien", true)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
        var addrUpdated = await (await freshCustomer.PutAsJsonAsync($"/api/v1/addresses/{addrCreated!.Id}",
            new UpsertCustomerAddressRequest("Le Hoang Nam", "0933333333", "VN-HN", "VN-HN-002", "20 Cau Giay", true)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
        Assert.Equal("VN-HN-002", addrUpdated!.WardCode);

        // 3. Guest Cart Merge + Quantity Update
        var prod = await _client.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var mergeResp = await freshCustomer.PostAsJsonAsync("/api/v1/cart/merge",
            new MergeCartRequest(new List<AddCartItemRequest> { new(prod!.Variants[0].Id, 1) }));
        mergeResp.EnsureSuccessStatusCode();
        var mergedCart = await mergeResp.Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        Assert.Single(mergedCart!.Items);

        var qtyResp = await freshCustomer.PatchAsJsonAsync($"/api/v1/cart/items/{mergedCart.Items[0].ItemId}",
            new UpdateCartItemQuantityRequest(2));
        qtyResp.EnsureSuccessStatusCode();
        var updatedCart = await qtyResp.Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        Assert.Equal(2, updatedCart!.Items[0].Quantity);

        // 4. Seller Full Catalog CRUD (Category, Occasion, PackingProfile, UpdateProduct, AddVariant, VerifyProviders)
        var cat = await (await seller.PostAsJsonAsync("/api/v1/catalog/categories",
            new UpsertCategoryRequest($"keychains-{Guid.NewGuid():N}", "Móc Khóa Len", "Wool Keychains")))
            .Content.ReadFromJsonAsync<CategoryDto>(JsonOpts);
        var occ = await (await seller.PostAsJsonAsync("/api/v1/catalog/occasions",
            new UpsertOccasionRequest($"teacher-day-{Guid.NewGuid():N}", "Ngày Nhà Giáo", "Teachers Day", 4)))
            .Content.ReadFromJsonAsync<OccasionDto>(JsonOpts);
        var pack = await (await seller.PostAsJsonAsync("/api/v1/catalog/packing-profiles",
            new UpsertPackingProfileRequest("Mini Pouch 150g", 150, 12, 10, 6, true)))
            .Content.ReadFromJsonAsync<PackingProfileDto>(JsonOpts);
        Assert.NotNull(cat);
        Assert.NotNull(occ);
        Assert.NotNull(pack);

        var provCheck = await (await seller.PostAsync("/api/v1/store/verify-providers", null))
            .Content.ReadFromJsonAsync<ProviderConnectionStatusDto>(JsonOpts);
        Assert.True(provCheck!.PaymentReady && provCheck.ShippingReady);

        // 5. Custom Request: Q10 Reminder emits Notification + Commercialization Consent gates Draft Product (B06)
        var custom = await (await freshCustomer.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Custom Wool Shiba", "15cm Shiba", 550_000, null)))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        (await seller.PostAsync($"/api/v1/custom-requests/{custom!.Id}/remind-customer", null)).EnsureSuccessStatusCode();
        var notifs = await freshCustomer.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts);
        Assert.Contains(notifs!, n => n.Category == "CustomDesign");

        // Without consent -> 403 Forbidden
        var draftDenied = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/draft-product?categoryId={cat!.Id}", null);
        Assert.Equal(HttpStatusCode.Forbidden, draftDenied.StatusCode);

        // After Customer grants consent -> 201 Created draft product
        (await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/commercialization-consent/request", null)).EnsureSuccessStatusCode();
        (await freshCustomer.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/commercialization-consent/respond",
            new CommercializationConsentRequest(true, "Allowed for catalog"))).EnsureSuccessStatusCode();
        var draftOk = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/draft-product?categoryId={cat.Id}", null);
        Assert.Equal(HttpStatusCode.Created, draftOk.StatusCode);

        // 6. Order Item Preparation (B07) + Q06 Deadline Delay Proposal & Customer Acceptance + List endpoints
        var order = await (await freshCustomer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addrUpdated.Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        (await seller.PatchAsJsonAsync($"/api/v1/orders/{order!.Id}/items/{order.Items[0].Id}/preparation-status",
            new UpdateItemPreparationRequest(ItemPreparationStatus.InProgress))).EnsureSuccessStatusCode();

        var delayCase = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/propose-delay",
            new ProposeDeadlineDelayRequest(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)), "Extra yarn dye batch")))
            .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        var delayResp = await freshCustomer.PostAsJsonAsync($"/api/v1/after-sales/cases/{delayCase!.Id}/respond-delay",
            new RespondDeadlineDelayRequest(AcceptDelay: true, "Okay I can wait"));
        delayResp.EnsureSuccessStatusCode();

        Assert.NotEmpty((await freshCustomer.GetFromJsonAsync<List<AfterSalesCaseDto>>("/api/v1/after-sales/cases", JsonOpts))!);
        Assert.NotNull(await freshCustomer.GetFromJsonAsync<List<PaymentTransactionDto>>($"/api/v1/orders/{order.Id}/payments", JsonOpts));
        Assert.NotNull(await freshCustomer.GetFromJsonAsync<List<RefundRecordDto>>("/api/v1/refunds", JsonOpts));

        // 7. Review Summary + Weekly Leaderboard
        var revSummary = await _client.GetFromJsonAsync<ProductReviewSummaryDto>($"/api/v1/reviews/product/{prod.Id}/summary", JsonOpts);
        Assert.NotNull(revSummary);
        var weeklyBoard = await _client.GetFromJsonAsync<List<LeaderboardEntryDto>>("/api/v1/leaderboard/weekly", JsonOpts);
        Assert.NotNull(weeklyBoard);
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Decorex.Api";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
