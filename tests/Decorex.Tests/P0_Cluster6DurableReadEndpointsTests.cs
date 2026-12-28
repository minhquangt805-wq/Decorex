using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class P0_Cluster6DurableReadEndpointsTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_Cluster6DurableReadEndpointsTests(DecorexApiFactory factory)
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
    public async Task DurableReadEndpoints_ReloadFromAnotherSession_EnforceOwnershipAndOwnerDenial_And_GuardDuplicateResponses()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);
        var customer1SessionA = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);

        // Enable manual alternate carrier so manual quote can be proposed
        var s = await seller.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings", JsonOpts);
        (await seller.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
            s!.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail,
            s.PickupAddressLine, s.PickupProvinceCode, s.PickupWardCode,
            s.IsStorePaused, s.CodEnabled, s.MaxCodAmountVnd,
            s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
            s.GlobalBackorderCapacityLimit, ManualAlternateCarrierEnabled: true,
            s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled))).EnsureSuccessStatusCode();

        var addrs = await customer1SessionA.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var vSmall = prod!.Variants.First(v => v.Sku == "SUN-03");
        var vLarge = prod.Variants.First(v => v.Sku == "SUN-05");

        // Place Buy-Now COD order (Confirmed, PendingDispatch)
        var order = await (await customer1SessionA.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(vSmall.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var shipId = order!.Shipments[0].Id;

        // Before any manual quote exists -> GET returns 404 for owning customer & seller, 403 for other customer & owner
        Assert.Equal(HttpStatusCode.NotFound, (await customer1SessionA.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);

        // 1. Address amendment proposal (positive delta -> AwaitingCustomerApproval)
        var amend = await (await customer1SessionA.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Session B Recipient", "0912345678", "VN-DN", "VN-DN-001", "88 Sea View")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend!.Id}/review",
            new ReviewAddressAmendmentRequest(Approve: true, ShippingFeeDeltaVnd: 20_000, SellerNotes: "Zone surcharge"))).EnsureSuccessStatusCode();

        // 2. Manual carrier quote proposal
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote",
            new ProposeManualCarrierQuoteRequest("ViettelPost", 55_000, "Oversized wool box"))).EnsureSuccessStatusCode();

        // Fresh SECOND session for Customer1 (simulates page reload / another device!)
        var customer1SessionB = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);

        // Durable GET /orders/{id}/address-amendments from Session B & Seller -> 200 with full fields; Customer2 & Owner -> 403!
        var loadedAmends = await customer1SessionB.GetFromJsonAsync<List<AddressAmendmentDto>>($"/api/v1/orders/{order.Id}/address-amendments", JsonOpts);
        Assert.Single(loadedAmends!);
        Assert.Equal("AwaitingCustomerApproval", loadedAmends![0].Status);
        Assert.Equal(20_000, loadedAmends[0].ShippingFeeDeltaVnd);
        Assert.Equal(1, loadedAmends[0].VersionNumber);
        Assert.NotNull(loadedAmends[0].CustomerResponseDeadlineUtc);
        Assert.Contains(shipId, loadedAmends[0].AffectedShipmentIds);

        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/orders/{order.Id}/address-amendments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/orders/{order.Id}/address-amendments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/orders/{order.Id}/address-amendments")).StatusCode);

        // Durable GET /shipments/{id}/manual-quote from Session B & Seller -> 200; Customer2 & Owner -> 403!
        var loadedQuote = await customer1SessionB.GetFromJsonAsync<ManualCarrierQuoteDto>($"/api/v1/shipments/{shipId}/manual-quote", JsonOpts);
        Assert.Equal("ViettelPost", loadedQuote!.CarrierName);
        Assert.Equal(55_000, loadedQuote.QuotedFeeVnd);
        Assert.False(loadedQuote.CustomerApproved);

        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/shipments/{shipId}/manual-quote")).StatusCode);

        // Approve manual quote from Session B, then re-approving MUST fail with 409 MANUAL_QUOTE_ALREADY_APPROVED!
        (await customer1SessionB.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote/respond",
            new RespondManualCarrierQuoteRequest(true, loadedQuote.ProposedAtUtc))).EnsureSuccessStatusCode();
        var dupManualResp = await customer1SessionB.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote/respond",
            new RespondManualCarrierQuoteRequest(true, loadedQuote.ProposedAtUtc));
        Assert.Equal(HttpStatusCode.Conflict, dupManualResp.StatusCode);
        Assert.Contains("MANUAL_QUOTE_ALREADY_APPROVED", await dupManualResp.Content.ReadAsStringAsync());

        // Accept address amendment from Session B, then verify updated obligation ID is durable on reload!
        (await customer1SessionB.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend.Id}/respond",
            new RespondAddressAmendmentRequest(true))).EnsureSuccessStatusCode();
        var reloadedAmends = await customer1SessionB.GetFromJsonAsync<List<AddressAmendmentDto>>($"/api/v1/orders/{order.Id}/address-amendments", JsonOpts);
        Assert.Equal("Approved", reloadedAmends![0].Status);
        Assert.True(reloadedAmends[0].CustomerAccepted);
        Assert.NotNull(reloadedAmends[0].DeltaObligationId);

        // Required online fee differences are real liabilities; verify them before dispatch.
        var payOrder = (await customer1SessionB.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        foreach (var due in payOrder.Obligations.Where(o => o.Status == ObligationStatus.Pending && o.Type != ObligationType.CodBalance && !o.IsEstimateOnly))
        {
            using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay") { Content = JsonContent.Create(new SePayWebhookPayload($"MAN-ADDR-{Guid.NewGuid():N}", "in", due.AmountVnd, due.PaymentReference, "LocalSimulation", null)) };
            webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            (await _guest.SendAsync(webhook)).EnsureSuccessStatusCode();
        }
        // Dispatch & deliver so we can test Exchange durable GET
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.ManualAlternate, "ViettelPost", "VTP-READ-01", 55_000))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{shipId}/delivered?evidenceReference=MANUAL-POD-FIXTURE", null)).EnsureSuccessStatusCode();

        // 3. Exchange case proposal + durable GET from Session B & Seller; Customer2 & Owner -> 403; non-existent -> 404!
        Assert.Equal(HttpStatusCode.NotFound, (await customer1SessionB.GetAsync($"/api/v1/after-sales/{Guid.NewGuid()}/exchange")).StatusCode);

        var exch = await (await customer1SessionA.PostAsJsonAsync("/api/v1/after-sales/exchanges",
            new OpenExchangeCaseRequest(order.Id, order.Items[0].Id, 1, FeeResponsibility.CustomerVoluntary, "Upgrade to 5-stem")))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);
        (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch!.Id}/exchange/propose",
            new ProposeExchangeQuoteRequest(vLarge.Id, 15_000, FeeResponsibility.CustomerVoluntary, "15k discount"))).EnsureSuccessStatusCode();

        var loadedExch = await customer1SessionB.GetFromJsonAsync<ExchangeCaseDto>($"/api/v1/after-sales/{exch.Id}/exchange", JsonOpts);
        Assert.Equal(vLarge.Id, loadedExch!.ReplacementVariantId);
        Assert.Equal(125_000, loadedExch.PriceDeltaVnd);
        Assert.Equal(AfterSalesStatus.UnderReview, loadedExch.Status);

        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/after-sales/{exch.Id}/exchange")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/after-sales/{exch.Id}/exchange")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/after-sales/{exch.Id}/exchange")).StatusCode);

        // Respond once succeeds; duplicate response fails with 409 INVALID_EXCHANGE_STATE!
        (await customer1SessionB.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/respond",
            new RespondExchangeQuoteRequest(true, loadedExch.QuoteVersion))).EnsureSuccessStatusCode();
        var dupExchResp = await customer1SessionB.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/respond",
            new RespondExchangeQuoteRequest(true, loadedExch.QuoteVersion));
        Assert.Equal(HttpStatusCode.Conflict, dupExchResp.StatusCode);
        Assert.Contains("INVALID_EXCHANGE_STATE", await dupExchResp.Content.ReadAsStringAsync());
    }
}
