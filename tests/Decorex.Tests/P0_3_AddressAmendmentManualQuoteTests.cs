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
public sealed class P0_3_AddressAmendmentManualQuoteTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_3_AddressAmendmentManualQuoteTests(DecorexApiFactory factory)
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
    public async Task AddressAmendment_PositiveDelta_RequiresCustomerConsent_DeclinePreservesSnapshot_And_DispatchRaceGuards()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var originalRecipient = order!.RecipientName;
        var originalTotal = order.TotalAmountVnd;
        var originalObCount = order.Obligations.Count;

        // 1. Positive delta: Seller approves with +25,000 VND delta -> MUST enter AwaitingCustomerApproval, NOT overwrite Order or create QR!
        var amend1 = await (await customer.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Far Away Recipient", "0911222333", "VN-DN", "VN-DN-001", "100 Coastal Rd")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        var reviewed1 = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend1!.Id}/review",
            new ReviewAddressAmendmentRequest(Approve: true, ShippingFeeDeltaVnd: 25_000, SellerNotes: "Inter-province surcharge")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        Assert.Equal("AwaitingCustomerApproval", reviewed1!.Status);
        Assert.Null(reviewed1.DeltaObligationId);

        var orderBeforeConsent = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(originalRecipient, orderBeforeConsent!.RecipientName);
        Assert.Equal(originalTotal, orderBeforeConsent.TotalAmountVnd);
        Assert.Equal(originalObCount, orderBeforeConsent.Obligations.Count);

        // Customer DECLINES -> original address & total remain intact, zero charge created
        var declined = await (await customer.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend1.Id}/respond",
            new RespondAddressAmendmentRequest(Accept: false)))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        Assert.Equal("DeclinedByCustomer", declined!.Status);
        var orderAfterDecline = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(originalRecipient, orderAfterDecline!.RecipientName);
        Assert.Equal(originalTotal, orderAfterDecline.TotalAmountVnd);

        // 2. Negative delta (-10,000 VND): applies immediately & reduces total/obligation
        var amend2 = await (await customer.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Closer Recipient", "0911222444", "VN-HCM", "VN-HCM-001", "5 Near St")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        var reviewed2 = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend2!.Id}/review",
            new ReviewAddressAmendmentRequest(Approve: true, ShippingFeeDeltaVnd: -10_000, SellerNotes: "Closer zone discount")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        Assert.Equal("Approved", reviewed2!.Status);
        var orderAfterDec = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal("Closer Recipient", orderAfterDec!.RecipientName);
        Assert.Equal(originalTotal - 10_000, orderAfterDec.TotalAmountVnd);

        // 3. Dispatch race guard: propose positive delta, Seller dispatches before Customer accepts -> Customer accept returns 409!
        var amend3 = await (await customer.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Race Recipient", "0911222555", "VN-DN", "VN-DN-001", "200 Race Rd")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend3!.Id}/review",
            new ReviewAddressAmendmentRequest(Approve: true, ShippingFeeDeltaVnd: 15_000));

        // Seller dispatches shipment before customer consents
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{order.Shipments[0].Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null))).EnsureSuccessStatusCode();

        var raceResp = await customer.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend3.Id}/respond",
            new RespondAddressAmendmentRequest(Accept: true));
        Assert.Equal(HttpStatusCode.Conflict, raceResp.StatusCode);
        Assert.Contains("SHIPMENT_ALREADY_DISPATCHED", await raceResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ManualAlternateCarrierQuote_BlocksZeroFee_RequiresConsentBeforeDispatch_And_CustomShipDecreaseWorks()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        // Enable ManualAlternateCarrierEnabled via Seller settings API
        var s = await seller.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings", JsonOpts);
        (await seller.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
            s!.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail,
            s.PickupAddressLine, s.PickupProvinceCode, s.PickupWardCode,
            s.IsStorePaused, s.CodEnabled, s.MaxCodAmountVnd,
            s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
            s.GlobalBackorderCapacityLimit, ManualAlternateCarrierEnabled: true,
            s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled))).EnsureSuccessStatusCode();

        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var shipId = order!.Shipments[0].Id;

        // 1. Fake zero fee rejected (400)
        var zeroResp = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote",
            new ProposeManualCarrierQuoteRequest("ViettelPost", QuotedFeeVnd: 0, Notes: "Fake free"));
        Assert.Equal(HttpStatusCode.BadRequest, zeroResp.StatusCode);

        // 2. Propose valid manual quote -> dispatch blocked until customer approves!
        var quote = await (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote",
            new ProposeManualCarrierQuoteRequest("ViettelPost", QuotedFeeVnd: 45_000, Notes: "Fragile box")))
            .Content.ReadFromJsonAsync<ManualCarrierQuoteDto>(JsonOpts);
        Assert.False(quote!.CustomerApproved);

        var blockedDispatch = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.ManualAlternate, "ViettelPost", "VTP-001", 45_000));
        Assert.Equal(HttpStatusCode.Conflict, blockedDispatch.StatusCode);
        Assert.Contains("MANUAL_QUOTE_NOT_APPROVED", await blockedDispatch.Content.ReadAsStringAsync());

        // Seller re-proposes: stale UI cannot accept a version it did not actually see.
        var refreshed = await (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote",
            new ProposeManualCarrierQuoteRequest("ViettelPost", QuotedFeeVnd: 45_000, Notes: "Revised handling note")))
            .Content.ReadFromJsonAsync<ManualCarrierQuoteDto>(JsonOpts);
        Assert.NotEqual(quote.ProposedAtUtc, refreshed!.ProposedAtUtc);
        var stale = await customer.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote/respond",
            new RespondManualCarrierQuoteRequest(true, quote.ProposedAtUtc));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("STALE_MANUAL_QUOTE", await stale.Content.ReadAsStringAsync());

        // 3. Customer approves -> dispatch succeeds!
        var approved = await (await customer.PostAsJsonAsync($"/api/v1/shipments/{shipId}/manual-quote/respond",
            new RespondManualCarrierQuoteRequest(Accept: true, ExpectedProposedAtUtc: refreshed.ProposedAtUtc)))
            .Content.ReadFromJsonAsync<ManualCarrierQuoteDto>(JsonOpts);
        Assert.True(approved!.CustomerApproved);

        var beforePaidDispatch = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.ManualAlternate, "ViettelPost", "VTP-001", 45_000));
        Assert.Equal(HttpStatusCode.Conflict, beforePaidDispatch.StatusCode);
        Assert.Contains("ONLINE_BALANCE_UNPAID", await beforePaidDispatch.Content.ReadAsStringAsync());
        var payOrder = (await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        foreach (var due in payOrder.Obligations.Where(o => o.Status == ObligationStatus.Pending && o.Type != ObligationType.CodBalance && !o.IsEstimateOnly))
        {
            using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay") { Content = JsonContent.Create(new SePayWebhookPayload($"MAN-DELTA-{Guid.NewGuid():N}", "in", due.AmountVnd, due.PaymentReference, "LocalSimulation", null)) };
            webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            (await _guest.SendAsync(webhook)).EnsureSuccessStatusCode();
        }
        var okDispatch = await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.ManualAlternate, "ViettelPost", "VTP-001", 45_000));
        okDispatch.EnsureSuccessStatusCode();

        // 4. Custom order shipping DECREASE works
        var customReq = await (await customer.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Custom Decrease Ship Test", "Small yarn charm", 150_000, null)))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{customReq!.Id}/revisions",
            new ProposeDesignRevisionRequest("Final design", null)))
            .Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{customReq.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();
        var cQuote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{customReq.Id}/quotes",
            new CreateCustomQuoteRequest(200_000, 30_000, 50_000, 5, 3)))
            .Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{customReq.Id}/quotes/{cQuote!.Id}/accept", null)).EnsureSuccessStatusCode();

        var customOrder = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, PreferCodForRemainingBalance: true, AcceptedCustomRequestId: customReq.Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(0, customOrder!.AgreedShippingFeeVnd);
        Assert.Equal(30_000, customOrder.UnconfirmedShippingEstimateVnd);
        Assert.DoesNotContain(customOrder.Obligations, o => o.IsEstimateOnly && o.QrCodePayload != null);
        (await seller.PostAsJsonAsync($"/api/v1/orders/{customOrder.Id}/shipping-adjustments", new ProposeCustomShippingAdjustmentRequest(30_000, "Confirm original estimate"))).EnsureSuccessStatusCode();
        customOrder = (await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{customOrder.Id}", JsonOpts))!;
        Assert.Null(customOrder.UnconfirmedShippingEstimateVnd);
        var beforeShip = customOrder.AgreedShippingFeeVnd;
        var beforeTotal = customOrder.TotalAmountVnd;

        var decResp = await seller.PostAsJsonAsync($"/api/v1/orders/{customOrder.Id}/shipping-adjustments",
            new ProposeCustomShippingAdjustmentRequest(Math.Max(10_000, beforeShip - 10_000), "Lighter parcel than estimated"));
        decResp.EnsureSuccessStatusCode();
        var afterCustomOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{customOrder.Id}", JsonOpts);
        Assert.True(afterCustomOrder!.AgreedShippingFeeVnd < beforeShip);
        Assert.True(afterCustomOrder.TotalAmountVnd < beforeTotal);
    }
}
