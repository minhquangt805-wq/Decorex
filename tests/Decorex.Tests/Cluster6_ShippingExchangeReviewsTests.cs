using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
        var lookup="/api/v1/orders?orderNumber="+Uri.EscapeDataString(order.OrderNumber);
        Assert.Contains((await seller.GetFromJsonAsync<PagedResult<OrderDetailDto>>(lookup,JsonOpts))!.Items,x=>x.Id==order.Id);
        Assert.Contains((await customer1.GetFromJsonAsync<PagedResult<OrderDetailDto>>(lookup,JsonOpts))!.Items,x=>x.Id==order.Id);
        using(var other=await LoginAsAsync(DevelopmentDataSeeder.Customer2Email))
            Assert.Empty((await other.GetFromJsonAsync<PagedResult<OrderDetailDto>>(lookup,JsonOpts))!.Items);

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
        var eligiblePath=$"/api/v1/reviews/product/{prod.Id}/eligible-orders";
        var customer2=await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var eligible=await customer1.GetFromJsonAsync<List<ReviewEligibleOrderDto>>(eligiblePath,JsonOpts);
        Assert.Contains(eligible!,x=>x.OrderId==order.Id);
        Assert.DoesNotContain((await customer2.GetFromJsonAsync<List<ReviewEligibleOrderDto>>(eligiblePath,JsonOpts))!,x=>x.OrderId==order.Id);
        Assert.Equal(HttpStatusCode.Unauthorized,(await _guest.GetAsync(eligiblePath)).StatusCode);
        var rev = await (await customer1.PostAsJsonAsync("/api/v1/reviews",
            new CreateReviewRequest(prod.Id, order.Id, 5, "Beautiful handmade sunflowers!", false, false)))
            .Content.ReadFromJsonAsync<ProductReviewDto>(JsonOpts);
        Assert.NotNull(rev);
        var publicReview=(await _guest.GetFromJsonAsync<PagedResult<ProductReviewDto>>($"/api/v1/reviews/product/{prod.Id}",JsonOpts))!.Items.Single(x=>x.Id==rev!.Id);
        Assert.Null(publicReview.OrderId);
        Assert.DoesNotContain((await customer1.GetFromJsonAsync<List<ReviewEligibleOrderDto>>(eligiblePath,JsonOpts))!,x=>x.OrderId==order.Id);
        Assert.Contains((await customer1.GetFromJsonAsync<PagedResult<ManagedReviewDto>>("/api/v1/reviews/manage",JsonOpts))!.Items,x=>x.Id==rev.Id&&x.OrderId==order.Id);
        Assert.DoesNotContain((await customer2.GetFromJsonAsync<PagedResult<ManagedReviewDto>>("/api/v1/reviews/manage",JsonOpts))!.Items,x=>x.Id==rev.Id);
        Assert.Contains((await seller.GetFromJsonAsync<PagedResult<ManagedReviewDto>>("/api/v1/reviews/manage",JsonOpts))!.Items,x=>x.Id==rev.Id);
        var reports=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>customer2.PostAsJsonAsync($"/api/v1/reviews/{rev.Id}/report",new ReportReviewRequest("Synthetic QA report"))));
        Assert.All(reports,r=>r.EnsureSuccessStatusCode());
        Assert.Single((await seller.GetFromJsonAsync<List<ReviewReportDto>>("/api/v1/reviews/reports",JsonOpts))!,r=>r.ReviewId==rev.Id&&!r.Resolved);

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

    [Fact]
    public async Task ExchangeFailedInspection_ReconcilesDeltas_AndReleasesOnlyExactLinkedHold()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var product = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var original = product!.Variants.Single(v => v.Sku == "SUN-03");
        var replacement = product.Variants.Single(v => v.Sku == "SUN-05");
        var created = await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id,
            PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(original.Id, 3)));
        created.EnsureSuccessStatusCode();
        var order = (await created.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts))!;
        async Task Pay(PaymentObligationDto obligation, long amount)
        {
            using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
            webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            webhook.Content = JsonContent.Create(new SePayWebhookPayload($"EXCHANGE-REJECT-{Guid.NewGuid():N}", "in", amount, obligation.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(webhook)).EnsureSuccessStatusCode();
        }
        var originalObligation = order.Obligations.Single(o => o.Status == ObligationStatus.Pending);
        await Pay(originalObligation, originalObligation.AmountVnd);
        var ship = order.Shipments.Single();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{ship.Id}/delivered", null)).EnsureSuccessStatusCode();
        (await customer.PostAsync($"/api/v1/shipments/{ship.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();
        async Task<ExchangeCaseDto> AcceptExchange(long discount)
        {
            var openedResp = await customer.PostAsJsonAsync("/api/v1/after-sales/exchanges", new OpenExchangeCaseRequest(order.Id,
                order.Items[0].Id, 1, FeeResponsibility.CustomerVoluntary, "Exchange rejection regression"));
            openedResp.EnsureSuccessStatusCode();
            var opened = (await openedResp.Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts))!;
            var proposalResp = await seller.PostAsJsonAsync($"/api/v1/after-sales/{opened.Id}/exchange/propose",
                new ProposeExchangeQuoteRequest(replacement.Id, discount, FeeResponsibility.CustomerVoluntary, "Agreed replacement"));
            proposalResp.EnsureSuccessStatusCode();
            var proposal = (await proposalResp.Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts))!;
            var response = await customer.PostAsJsonAsync($"/api/v1/after-sales/{opened.Id}/exchange/respond", new RespondExchangeQuoteRequest(true, proposal.QuoteVersion));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts))!;
        }
        async Task FailInspection(ExchangeCaseDto exchange)
        {
            var response = await seller.PostAsJsonAsync($"/api/v1/after-sales/{exchange.Id}/exchange/receive-return", new ReceiveExchangeReturnRequest(false, false, "Inspection did not pass"));
            response.EnsureSuccessStatusCode();
            Assert.Equal(AfterSalesStatus.Rejected, (await response.Content.ReadFromJsonAsync<ExchangeCaseDto>(JsonOpts))!.Status);
        }
        var unpaidCase = await AcceptExchange(20_000);
        var partialPaidCase = await AcceptExchange(20_000);
        var cheaperCase = await AcceptExchange(200_000);
        Assert.True(unpaidCase.PriceDeltaVnd > 0 && partialPaidCase.PriceDeltaVnd > 0 && cheaperCase.PriceDeltaVnd < 0);
        var current = (await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        var paidDelta = partialPaidCase.PriceDeltaVnd / 2;
        await Pay(current.Obligations.Single(o => o.Id == partialPaidCase.DeltaObligationId), paidDelta);
        await FailInspection(unpaidCase);
        // Two concurrent-like accepted exchanges share identical order/SKU/quantity; only the rejected case's hold may release.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var failed = await db.AfterSalesCases.AsNoTracking().SingleAsync(c => c.Id == unpaidCase.Id);
            var active = await db.AfterSalesCases.AsNoTracking().SingleAsync(c => c.Id == partialPaidCase.Id);
            Assert.NotNull(failed.ReplacementStockReservationId);
            Assert.NotNull(active.ReplacementStockReservationId);
            Assert.NotEqual(failed.ReplacementStockReservationId, active.ReplacementStockReservationId);
            Assert.True((await db.StockReservations.AsNoTracking().SingleAsync(r => r.Id == failed.ReplacementStockReservationId)).IsReleased);
            Assert.False((await db.StockReservations.AsNoTracking().SingleAsync(r => r.Id == active.ReplacementStockReservationId)).IsReleased);
        }
        await FailInspection(partialPaidCase);
        await FailInspection(cheaperCase);
        var final = (await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts))!;
        Assert.Equal(order.TotalAmountVnd, final.TotalAmountVnd);
        Assert.Equal(originalObligation.AmountVnd + paidDelta, final.PaidAmountVnd);
        Assert.Equal(0, final.RefundedAmountVnd);
        Assert.Equal(ObligationStatus.Cancelled, final.Obligations.Single(o => o.Id == unpaidCase.DeltaObligationId).Status);
        var paidObligation = final.Obligations.Single(o => o.Id == partialPaidCase.DeltaObligationId);
        Assert.Equal(ObligationStatus.Cancelled, paidObligation.Status);
        Assert.Equal(paidDelta, paidObligation.PaidAmountVnd);
        var refunds = (await customer.GetFromJsonAsync<List<RefundRecordDto>>("/api/v1/refunds", JsonOpts))!;
        var refund = Assert.Single(refunds, r => r.AfterSalesCaseId == partialPaidCase.Id);
        Assert.Equal(paidDelta, refund.AmountVnd);
        Assert.Equal(RefundStatus.PendingApproval, refund.Status);
        Assert.Equal(RefundStatus.Rejected, Assert.Single(refunds, r => r.AfterSalesCaseId == cheaperCase.Id).Status);
        Assert.DoesNotContain(refunds, r => r.AfterSalesCaseId == unpaidCase.Id);
        var retry = await seller.PostAsJsonAsync($"/api/v1/after-sales/{partialPaidCase.Id}/exchange/receive-return", new ReceiveExchangeReturnRequest(false, false, "Retry"));
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
    }

}
