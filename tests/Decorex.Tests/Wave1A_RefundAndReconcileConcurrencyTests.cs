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
public sealed class Wave1A_RefundAndReconcileConcurrencyTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Wave1A_RefundAndReconcileConcurrencyTests(DecorexApiFactory factory)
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
    public async Task Wave1A_RefundConcurrency_IdempotencyCollision_ReservedVsExecuted_And_CumulativeLedgerCap()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03"); // 280,000 VND

        // Place full online order, pay in full, dispatch, deliver, confirm receipt -> Completed
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ob = order!.Obligations.First(o => o.Status == ObligationStatus.Pending);

        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-W1A-{Guid.NewGuid():N}", "in", ob.AmountVnd, ob.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        var shipId = order.Shipments[0].Id;
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipId}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{shipId}/delivered", null)).EnsureSuccessStatusCode();
        (await customer.PostAsync($"/api/v1/shipments/{shipId}/confirm-receipt", null)).EnsureSuccessStatusCode();

        var paidTotal = ob.AmountVnd; // 280,000 goods + shipping (~30,000) = ~310,000
        var netGoods = order.SubtotalVnd - order.VoucherDiscountVnd; // 280,000

        // 1. Manual refund starts Approved (reserved) -> MUST NOT increment order.RefundedAmountVnd until executed!
        var manualKey = $"W1A-MAN-{Guid.NewGuid():N}";
        var manResp = await seller.PostAsJsonAsync("/api/v1/refunds",
            new CreateRefundRequest(order.Id, null, manualKey, 100_000, ExecutionMode: "Manual"));
        Assert.Equal(HttpStatusCode.Created, manResp.StatusCode);
        var manDto = await manResp.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts);
        Assert.Equal(RefundStatus.Approved, manDto!.Status);

        var afterManual = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(0, afterManual!.RefundedAmountVnd); // NOT paid out yet!
        // Uncertain payout remains reserved, and no retry can occur until there is verified reconciliation evidence.
        var unknown = await seller.PostAsJsonAsync($"/api/v1/refunds/{manDto.Id}/execution-failure", new ReportRefundExecutionFailureRequest(true, "Bank request timed out"));
        unknown.EnsureSuccessStatusCode();
        Assert.Equal(RefundStatus.Unknown, (await unknown.Content.ReadFromJsonAsync<RefundRecordDto>(JsonOpts))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/v1/refunds/{manDto.Id}/reconcile-not-executed", new ResolveUnknownRefundRequest(false, "No evidence"))).StatusCode);
        var unresolved = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(0, unresolved!.RefundedAmountVnd);
        var sellerNotices = (await seller.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts))!;
        Assert.Single(sellerNotices, n => n.Category == "N31");

        // 2. Idempotency key payload collision (same key, DIFFERENT amount) -> MUST return 409 IDEMPOTENCY_KEY_CONFLICT!
        var collideResp = await seller.PostAsJsonAsync("/api/v1/refunds",
            new CreateRefundRequest(order.Id, null, manualKey, 90_000, ExecutionMode: "Manual"));
        Assert.Equal(HttpStatusCode.Conflict, collideResp.StatusCode);
        Assert.Contains("IDEMPOTENCY_KEY_CONFLICT", await collideResp.Content.ReadAsStringAsync());

        // 3. Concurrent refunds (2 parallel requests each asking for paidTotal - 100_000) ->
        //    Exactly ONE succeeds and ONE fails with 400 REFUND_EXCEEDS_PAID_BALANCE!
        var remainingCap = paidTotal - 100_000;
        var raceTasks = new[]
        {
            seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(order.Id, null, $"W1A-RACE-A-{Guid.NewGuid():N}", remainingCap, ExecutionMode: "Simulated")),
            seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(order.Id, null, $"W1A-RACE-B-{Guid.NewGuid():N}", remainingCap, ExecutionMode: "Simulated"))
        };
        var raceResults = await Task.WhenAll(raceTasks);
        var codes = raceResults.Select(r => r.StatusCode).ToList();
        Assert.Contains(HttpStatusCode.Created, codes);
        Assert.Contains(HttpStatusCode.BadRequest, codes);

        // Execute the manual refund -> now total Executed == paidTotal, and cumulative SpendLedger reversals MUST NOT exceed netGoods!
        (await seller.PostAsync($"/api/v1/refunds/{manDto.Id}/confirm-payout?externalReference=VCB-W1A-01", null)).EnsureSuccessStatusCode();

        (await seller.PostAsync($"/api/v1/refunds/{manDto.Id}/confirm-payout?externalReference=VCB-W1A-01", null)).EnsureSuccessStatusCode();
        var finalOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(paidTotal, finalOrder!.RefundedAmountVnd);
        var customerNotices = (await customer.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts))!;
        Assert.Equal(2, customerNotices.Count(n => n.Category == "N30"));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var totalRefundsInDb = await db.RefundRecords.Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected).SumAsync(r => r.AmountVnd);
        Assert.Equal(paidTotal, totalRefundsInDb);
        var totalReversedLedger = await db.SpendLedgerEntries.Where(e => e.OrderId == order.Id && e.SignedAmountVnd < 0).SumAsync(e => -e.SignedAmountVnd);
        Assert.Equal(netGoods, totalReversedLedger); // Strictly capped to netGoods (excludes shipping)!
    }

    [Fact]
    public async Task Wave1A_ReconcileUnmatched_PreservesExcess_And_RejectsZeroAllocationReconciliation()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var addrs = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = prod!.Variants.First(v => v.Sku == "SUN-03");

        var order = await (await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ob = order!.Obligations.First(o => o.Status == ObligationStatus.Pending);

        // Send an unmatched transfer whose amount EXCEEDS order total by +45,000 VND
        var unmatchedAmount = ob.AmountVnd + 45_000;
        using (var wh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            wh.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            wh.Content = JsonContent.Create(new SePayWebhookPayload(
                $"TX-UNM-EXC-{Guid.NewGuid():N}", "in", unmatchedAmount, "TYPO-REF-999", "LocalSimulation", null));
            (await _guest.SendAsync(wh)).EnsureSuccessStatusCode();
        }

        var unmatchedBefore = await seller.GetFromJsonAsync<List<UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        var txToReconcile = unmatchedBefore!.First(u => u.PaymentReference == "TYPO-REF-999");

        // Reconcile against order -> order PaidAmountVnd == ob.AmountVnd AND +45,000 excess preserved as new Unmatched!
        (await seller.PostAsJsonAsync($"/api/v1/payments/transactions/{txToReconcile.Id}/reconcile",
            new ReconcilePaymentRequest(order.Id, "Matched typo transfer"))).EnsureSuccessStatusCode();

        var afterOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(ob.AmountVnd, afterOrder!.PaidAmountVnd);

        var unmatchedAfter = await seller.GetFromJsonAsync<List<UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        var excessTx = unmatchedAfter!.FirstOrDefault(u => u.AmountVnd == 45_000 && u.PaymentReference.Contains("EXCESS"));
        Assert.NotNull(excessTx);

        // Attempting to reconcile that excess against the ALREADY PAID order MUST fail (409 NO_PENDING_OBLIGATION) and NOT hide the funds!
        var zeroAllocResp = await seller.PostAsJsonAsync($"/api/v1/payments/transactions/{excessTx!.Id}/reconcile",
            new ReconcilePaymentRequest(order.Id, "Should fail"));
        Assert.Equal(HttpStatusCode.Conflict, zeroAllocResp.StatusCode);
        Assert.Contains("NO_PENDING_OBLIGATION", await zeroAllocResp.Content.ReadAsStringAsync());

        var unmatchedStillThere = await seller.GetFromJsonAsync<List<UnmatchedPaymentDto>>("/api/v1/payments/unmatched", JsonOpts);
        Assert.Contains(unmatchedStillThere!, u => u.Id == excessTx.Id);
    }
}
