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
public sealed class Cluster6_ShippingExchangeReviewsTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster6_ShippingExchangeReviewsTests(DecorexApiFactory factory)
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
    public async Task Cluster6_PreHandoffAddressAmendment_ExchangeReturnInspectionDeltaGuards_And_ReviewSupplementModeration()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var vSmall = prod!.Variants.First(v => v.Sku == "SUN-03"); // 280,000 VND
        var vLarge = prod.Variants.First(v => v.Sku == "SUN-05"); // 420,000 VND

        // Place Buy-Now order with COD so it starts Confirmed immediately
        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(vSmall.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, order!.Status);

        // 1. Pre-handoff Address Amendment succeeds before dispatch
        var amend = await (await customer1.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Updated Recipient", "0988777666", "VN-HCM", "VN-HCM-001", "99 Nguyen Hue")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        Assert.Equal("PendingSellerReview", amend!.Status);

        var reviewed = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments/{amend.Id}/review",
            new ReviewAddressAmendmentRequest(Approve: true, ShippingFeeDeltaVnd: 0, SellerNotes: "Updated before pickup")))
            .Content.ReadFromJsonAsync<AddressAmendmentDto>(JsonOpts);
        Assert.Equal("Approved", reviewed!.Status);

        // Dispatch shipment -> subsequent address amendment MUST be blocked (409 SHIPMENT_ALREADY_DISPATCHED)
        var shipId = order.Shipments[0].Id;
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null))).EnsureSuccessStatusCode();

        var postHandoffAmend = await customer1.PostAsJsonAsync($"/api/v1/orders/{order.Id}/address-amendments",
            new CreateAddressAmendmentRequest("Too Late", "0988777666", "VN-DN", "VN-DN-001", "1 Bach Dang"));
        Assert.Equal(HttpStatusCode.Conflict, postHandoffAmend.StatusCode);
        Assert.Contains("SHIPMENT_ALREADY_DISPATCHED", await postHandoffAmend.Content.ReadAsStringAsync());

        // Mark delivered
        (await seller.PostAsync($"/api/v1/shipments/{shipId}/delivered", null)).EnsureSuccessStatusCode();

        // 2. Line+Qty Exchange: SUN-03 (280k) -> SUN-05 (420k) with 20k Seller discount => PriceDelta = +120k
        var exch = await (await customer1.PostAsJsonAsync("/api/v1/after-sales/exchanges",
            new OpenExchangeCaseRequest(order.Id, order.Items[0].Id, 1, FeeResponsibility.CustomerVoluntary, "Want larger 5-stem bouquet")))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);
        Assert.Equal(280_000, exch!.OldItemCreditVnd);

        var proposed = await (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/propose",
            new ProposeExchangeQuoteRequest(vLarge.Id, SellerDiscountVnd: 20_000, FeeResponsibility.CustomerVoluntary, "20k loyalty discount")))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);
        Assert.Equal(120_000, proposed!.PriceDeltaVnd);

        var revised = (await (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/propose",
            new ProposeExchangeQuoteRequest(vLarge.Id, SellerDiscountVnd: 20_000, FeeResponsibility.CustomerVoluntary, "Confirmed updated notes"))).Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts))!;
        Assert.Equal(proposed.QuoteVersion + 1, revised.QuoteVersion);
        var stale = await customer1.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/respond", new RespondExchangeQuoteRequest(true, proposed.QuoteVersion));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("STALE_EXCHANGE_QUOTE", await stale.Content.ReadAsStringAsync());
        var accepted = await (await customer1.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/respond",
            new RespondExchangeQuoteRequest(true, revised.QuoteVersion)))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);
        Assert.NotNull(accepted!.DeltaObligationId);

        // Guard A: Cannot dispatch replacement before return receipt & inspection -> 409 RETURN_INSPECTION_REQUIRED
        var earlyDispatch = await seller.PostAsync($"/api/v1/after-sales/{exch.Id}/exchange/dispatch-replacement", null);
        Assert.Equal(HttpStatusCode.Conflict, earlyDispatch.StatusCode);
        Assert.Contains("RETURN_INSPECTION_REQUIRED", await earlyDispatch.Content.ReadAsStringAsync());

        // Receive & pass inspection
        (await seller.PostAsJsonAsync($"/api/v1/after-sales/{exch.Id}/exchange/receive-return",
            new ReceiveExchangeReturnRequest(InspectionPassed: true, RestoreStock: true, "Mint condition"))).EnsureSuccessStatusCode();

        // Guard B: Cannot dispatch replacement before due delta is paid -> 409 EXCHANGE_DELTA_UNPAID
        var unpaidDispatch = await seller.PostAsync($"/api/v1/after-sales/{exch.Id}/exchange/dispatch-replacement", null);
        Assert.Equal(HttpStatusCode.Conflict, unpaidDispatch.StatusCode);
        Assert.Contains("EXCHANGE_DELTA_UNPAID", await unpaidDispatch.Content.ReadAsStringAsync());

        // Pay delta obligation via SePay webhook -> dispatch replacement succeeds!
        var refreshedOrder = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        var deltaOb = refreshedOrder!.Obligations.First(o => o.Id == accepted.DeltaObligationId);
        using var whReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        whReq.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        whReq.Content = JsonContent.Create(new SePayWebhookPayload(
            $"TX-EXCH-{Guid.NewGuid():N}", "in", deltaOb.AmountVnd, deltaOb.PaymentReference, "LocalSimulation", null));
        (await _guest.SendAsync(whReq)).EnsureSuccessStatusCode();

        var dispatchedExch = await (await seller.PostAsync($"/api/v1/after-sales/{exch.Id}/exchange/dispatch-replacement", null))
            .Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts);
        Assert.Equal(AfterSalesStatus.Resolved, dispatchedExch!.Status);
        Assert.NotNull(dispatchedExch.ReplacementDispatchedAtUtc);

        // 3. Immutable Original Review + Max 1 Supplement within 90d + Media-Only Moderation & Appeal
        var rev = await (await customer1.PostAsJsonAsync("/api/v1/reviews",
            new CreateReviewRequest(prod.Id, order.Id, 5, "Beautiful handmade sunflowers!", false, false)))
            .Content.ReadFromJsonAsync<ProductReviewDto>(JsonOpts);
        Assert.NotNull(rev);

        var supp = await (await customer1.PostAsJsonAsync($"/api/v1/reviews/{rev!.Id}/supplement",
            new AddReviewSupplementRequest("Still looks brand new after 2 weeks!")))
            .Content.ReadFromJsonAsync<ReviewDetailExtendedDto>(JsonOpts);
        Assert.Equal(5, supp!.Rating); // Original rating immutable
        Assert.Equal("Still looks brand new after 2 weeks!", supp.SupplementComment);

        // 2nd supplement rejected -> 409 SUPPLEMENT_ALREADY_USED
        var secondSupp = await customer1.PostAsJsonAsync($"/api/v1/reviews/{rev.Id}/supplement",
            new AddReviewSupplementRequest("Another update"));
        Assert.Equal(HttpStatusCode.Conflict, secondSupp.StatusCode);

        // Media-only moderation + Customer appeal
        var mod = await (await seller.PostAsJsonAsync($"/api/v1/reviews/{rev.Id}/moderate",
            new ModerateReviewRequest(HideEntireReview: false, HideMediaOnly: true, "Blurry photo")))
            .Content.ReadFromJsonAsync<ReviewDetailExtendedDto>(JsonOpts);
        Assert.False(mod!.IsHidden);
        Assert.True(mod.IsMediaHidden);

        var appealed = await (await customer1.PostAsJsonAsync($"/api/v1/reviews/{rev.Id}/appeal",
            new AppealReviewModerationRequest("Photo was taken in warm lighting, please review.")))
            .Content.ReadFromJsonAsync<ReviewDetailExtendedDto>(JsonOpts);
        Assert.NotNull(appealed!.AppealedAtUtc);
    }
}
